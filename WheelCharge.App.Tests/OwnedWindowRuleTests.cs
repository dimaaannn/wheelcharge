using System.Text.RegularExpressions;

namespace WheelCharge.App.Tests;

/// <summary>
/// Замок к правилу «у окна есть хозяин» (AGENTS.md, docs/APP-DESIGN.md §8): показать диалог мимо
/// <c>OwnedWindow</c> — уронить сборку.
/// <para>
/// Тест смотрит на исходники, а не на поведение, и это осознанно: сам дефект — брошенное окно —
/// проявляется только при смерти экрана (поворот, смена темы, самозакрытие), то есть там, где
/// обычный тест его не увидит. Зато вызов, которым он заводится, виден в тексте всегда. У коллег
/// без такого замка нашлось девять брошенных окон за один обход.
/// </para>
/// </summary>
public class OwnedWindowRuleTests
{
    [Fact]
    public void Ни_один_диалог_не_показывается_мимо_хозяина()
    {
        var offenders = new List<string>();

        foreach (var file in AndroidSources())
        {
            if (Path.GetFileName(file) == "OwnedWindow.cs") continue;   // сам хозяин — ему и звать

            var lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
                if (Regex.IsMatch(lines[i], @"\.Show\(\s*\)"))
                    offenders.Add($"{Path.GetFileName(file)}:{i + 1}");
        }

        Assert.True(offenders.Count == 0,
            "Окно показано мимо OwnedWindow — оно переживёт свой экран (AGENTS.md, «у окна есть " +
            "хозяин»). Места: " + string.Join(", ", offenders));
    }

    /// <summary>Исходники экранных проектов; сборочный мусор пропускается.</summary>
    private static IEnumerable<string> AndroidSources()
    {
        string root = RepositoryRoot();
        string[] projects = ["WheelCharge.Ui.Droid", "WheelCharge.Droid", "WheelCharge.Lab.Droid"];

        return projects
            .Select(p => Path.Combine(root, p))
            .SelectMany(dir => Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));
    }

    /// <summary>Корень репозитория — вверх от сборки до солюшена; путь в тест не зашивается.</summary>
    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "WheelCharge.slnx")))
            dir = dir.Parent;

        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
