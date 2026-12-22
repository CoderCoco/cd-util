using System.Text.RegularExpressions;

namespace CdUtil.Tests.Window;

/// <summary>The app never speaks as "I". Read from the source: every string literal and XAML text.</summary>
public class AppVoiceTests
{
    private static readonly Regex FirstPerson = new(
        @"\bI\b(?!/O)|\b(?i:me|my|we|our|us)\b", RegexOptions.CultureInvariant);

    // A quoted C# string (verbatim and interpolated included); comment lines are dropped first.
    private static readonly Regex Literal = new("\"(?:\\\\.|[^\"\\\\\r\n])*\"", RegexOptions.CultureInvariant);

    private static readonly Regex XamlComment = new("<!--.*?-->", RegexOptions.Singleline);
    private static readonly Regex XamlText = new("\"[^\"]*\"|>[^<>]*<", RegexOptions.CultureInvariant);

    // A button that speaks for the person pressing it, not for the app.
    private const string PersonsWords = "Stop here and keep what I have";

    private static string Root()
    {
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at is not null; at = at.Parent)
        {
            if (Directory.Exists(Path.Combine(at.FullName, "src", "CdUtil.Core")))
            {
                return Path.Combine(at.FullName, "src");
            }
        }

        throw new DirectoryNotFoundException("The source folder was not found above the test assembly.");
    }

    private static IEnumerable<string> Sources(string pattern) =>
        Directory.EnumerateFiles(Root(), pattern, SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    // @spec UI-164
    [Fact]
    public void No_string_the_app_could_show_speaks_in_the_first_person()
    {
        var found = new List<string>();
        var read = 0;
        foreach (var path in Sources("*.cs"))
        {
            var code = string.Join('\n', File.ReadLines(path).Where(l => !l.TrimStart().StartsWith("//")));
            foreach (Match literal in Literal.Matches(code))
            {
                read++;
                if (FirstPerson.IsMatch(literal.Value))
                {
                    found.Add($"{Path.GetFileName(path)}: {literal.Value}");
                }
            }
        }

        foreach (var path in Sources("*.xaml"))
        {
            foreach (Match text in XamlText.Matches(XamlComment.Replace(File.ReadAllText(path), "")))
            {
                read++;
                if (FirstPerson.IsMatch(text.Value.Replace(PersonsWords, "")))
                {
                    found.Add($"{Path.GetFileName(path)}: {text.Value.Trim()}");
                }
            }
        }

        Assert.True(read > 500, $"Only {read} strings were read.");
        Assert.Empty(found);
    }
}
