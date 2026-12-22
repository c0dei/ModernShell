using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace ModernShell.Tests;

/// <summary>ソースを読んで、画面の文言の英訳が抜けていないかを確かめる。</summary>
public class LocalizationTests
{
    private const string Literal = "\"((?:\\\\.|[^\"\\\\\\n])*)\"";

    private static string SourceRoot([CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "src"));

    private static Dictionary<string, string> Translations() =>
        Regex.Matches(File.ReadAllText(Path.Combine(SourceRoot(), "Core", "LocStrings.cs")), @"\[\s*" + Literal + @"\s*\]\s*=\s*" + Literal)
            .GroupBy(m => m.Groups[1].Value)
            .ToDictionary(g => g.Key, g => g.Last().Groups[2].Value);

    [Fact]
    public void EveryLiteralPassedToTranslation_HasEnglish()
    {
        var en = Translations();
        var missing = Directory.EnumerateFiles(SourceRoot(), "*.cs", SearchOption.AllDirectories)
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\bL\.[TF]\(\s*" + Literal)
                .Select(m => (file: Path.GetFileName(f), text: m.Groups[1].Value)))
            .Where(x => Regex.IsMatch(x.text, @"[぀-ヿ一-鿿]") && !en.ContainsKey(x.text))
            .Select(x => x.file + ": " + x.text)
            .Distinct()
            .ToList();
        Assert.True(missing.Count == 0, "英訳がありません（src/Core/LocStrings.cs に足してください）:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void Translations_UseTheSamePlaceholders()
    {
        static string Holes(string s) => string.Join(",", Regex.Matches(s, @"\{(\d+)").Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x));
        var wrong = Translations().Where(p => Holes(p.Key) != Holes(p.Value)).Select(p => p.Key + " → " + p.Value).ToList();
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }
}
