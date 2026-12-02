using System.Reflection;
using System.Text.RegularExpressions;

namespace Hypapdf.Tests;

public class ReadmeTests
{
    private static readonly HashSet<string> Inherited = ["ToString", "Equals", "GetHashCode", "Deconstruct", "<Clone>$", "EqualityContract", "GetEnumerator", "Item"];

    [Fact]
    public void ReadmeNamesEveryPublicTypeAndMember()
    {
        var readme = File.ReadAllText(FindReadme());
        var missing = new List<string>();
        foreach (var type in typeof(PdfDocument).Assembly.GetExportedTypes())
        {
            if (!Mentions(readme, type.Name))
            {
                missing.Add(type.Name);
            }

            var names = type.IsEnum
                ? Enum.GetNames(type)
                : type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Where(m => m is not ConstructorInfo and not MethodInfo { IsSpecialName: true } && !(m is FieldInfo f && f.FieldType == typeof(PdfName)))
                    .Select(m => m.Name)
                    .Where(n => !Inherited.Contains(n));
            missing.AddRange(names.Distinct().Where(n => !Mentions(readme, n)).Select(n => $"{type.Name}.{n}"));
        }

        Assert.True(missing.Count == 0, "dotnet/README.md does not document: " + string.Join(", ", missing));
    }

    private static bool Mentions(string text, string name) =>
        Regex.IsMatch(text, $"(?<![A-Za-z0-9_]){Regex.Escape(name)}(?![A-Za-z0-9_])");

    private static string FindReadme()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "README.md");
            if (File.Exists(path) && File.Exists(Path.Combine(dir.FullName, "Hypapdf.sln")))
            {
                return path;
            }
        }

        throw new FileNotFoundException("dotnet/README.md was not found above the test directory.");
    }
}
