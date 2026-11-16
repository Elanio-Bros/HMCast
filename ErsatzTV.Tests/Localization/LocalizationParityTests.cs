using System.Text.RegularExpressions;
using System.Xml.Linq;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.Localization;

[TestFixture]
public class LocalizationParityTests
{
    private static readonly string[] TouchedPages =
    [
        "Index.razor",
        "Channels.razor",
        "Distribution.razor",
        "Libraries.razor",
        "LibraryView.razor",
        "Collections.razor",
        "Playlists.razor",
        "PlaylistEditor.razor",
        "ScheduleItemsEditor.razor",
        "Playouts.razor",
        "Commercials.razor",
        "ScreenLayouts.razor",
        "ScreenLayoutStudio.razor",
        "Settings.razor"
    ];

    private static readonly string[] TouchedShared =
    [
        "MainLayout.razor",
        "ChannelDialog.razor",
        "ChannelPreviewDialog.razor",
        "ChannelTimelineDialog.razor",
        "CommercialPresetDialog.razor",
        "CreateExternalCollectionDialog.razor",
        "CreateLocalLibraryDialog.razor",
        "CreateScreenLayoutDialog.razor",
        "EditLocalLibraryDialog.razor",
        "FFmpegProfileDialog.razor",
        "ItemCommercialsEditor.razor",
        "ScheduleTimelineRuler.razor",
        "ScreenLayoutConceptDialog.razor",
        "SmartCollectionDialog.razor",
        "SmartCollectionRuleBuilder.razor",
        "UniversalPlayoutDialog.razor"
    ];

    private string _ersatzTvDir = null!;

    [SetUp]
    public void SetUp()
    {
        string currentDir = TestContext.CurrentContext.TestDirectory;
        string? found = null;
        for (var i = 0; i < 6; i++)
        {
            string candidate = Path.Combine(currentDir, "ErsatzTV");
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "ErsatzTV.csproj")))
            {
                found = candidate;
                break;
            }

            DirectoryInfo? parent = Directory.GetParent(currentDir);
            if (parent == null)
            {
                break;
            }

            currentDir = parent.FullName;
        }

        found.ShouldNotBeNull("Could not find ErsatzTV project directory");
        _ersatzTvDir = found;
    }

    [Test]
    public void All_Locals_Resx_Should_Have_Exact_Key_Parity_With_PtBr()
    {
        string localsDir = Path.Combine(_ersatzTvDir, "Locals");
        Directory.Exists(localsDir).ShouldBeTrue();

        string[] neutralResxFiles = Directory.GetFiles(localsDir, "*.resx", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".pt-br.resx", StringComparison.OrdinalIgnoreCase) &&
                        !f.EndsWith(".pl.resx", StringComparison.OrdinalIgnoreCase) &&
                        !Path.GetFileName(f).Equals("Resources.resx", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        neutralResxFiles.Length.ShouldBeGreaterThan(25);

        var parityErrors = new List<string>();

        foreach (string enPath in neutralResxFiles)
        {
            string ptPath = Path.ChangeExtension(enPath, null) + ".pt-br.resx";
            string fileName = Path.GetFileName(enPath);

            if (!File.Exists(ptPath))
            {
                parityErrors.Add($"Missing Portuguese counterpart for {fileName} at {ptPath}");
                continue;
            }

            var enDoc = XDocument.Load(enPath);
            var ptDoc = XDocument.Load(ptPath);

            var enKeys = enDoc.Descendants("data")
                .Select(d => d.Attribute("name")?.Value)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n!)
                .ToHashSet();

            var ptKeys = ptDoc.Descendants("data")
                .Select(d => d.Attribute("name")?.Value)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n!)
                .ToHashSet();

            var missingInPt = enKeys.Except(ptKeys).ToList();
            var missingInEn = ptKeys.Except(enKeys).ToList();

            if (missingInPt.Count > 0)
            {
                parityErrors.Add($"{fileName}: keys missing in pt-br: {string.Join(", ", missingInPt)}");
            }

            if (missingInEn.Count > 0)
            {
                parityErrors.Add($"{fileName}: keys missing in EN: {string.Join(", ", missingInEn)}");
            }

            if (enKeys.Count != ptKeys.Count)
            {
                parityErrors.Add($"{fileName}: key count mismatch (EN: {enKeys.Count}, PT: {ptKeys.Count})");
            }
        }

        parityErrors.ShouldBeEmpty();
    }

    [Test]
    public void All_Touched_Razor_Files_Should_Have_Anchor_Classes()
    {
        string pagesDir = Path.Combine(_ersatzTvDir, "Pages");
        string sharedDir = Path.Combine(_ersatzTvDir, "Shared");
        string localsPagesDir = Path.Combine(_ersatzTvDir, "Locals", "Pages");
        string localsSharedDir = Path.Combine(_ersatzTvDir, "Locals", "Shared");

        var missingAnchors = new List<string>();

        foreach (string page in TouchedPages)
        {
            string razorPath = Path.Combine(pagesDir, page);
            File.Exists(razorPath).ShouldBeTrue($"Razor page file not found: {page}");

            string baseName = Path.GetFileNameWithoutExtension(page);
            // Anchor name mapping: Index.razor uses Dashboard
            string anchorName = baseName == "Index" ? "Dashboard" : baseName;

            bool hasAnchor = File.Exists(Path.Combine(localsPagesDir, $"{anchorName}.cs")) ||
                             File.Exists(Path.Combine(localsPagesDir, $"{anchorName}.Designer.cs"));

            if (!hasAnchor)
            {
                missingAnchors.Add($"Missing anchor class in Locals/Pages for {page} (expected {anchorName}.cs)");
            }
        }

        foreach (string shared in TouchedShared)
        {
            string razorPath = Path.Combine(sharedDir, shared);
            File.Exists(razorPath).ShouldBeTrue($"Razor shared file not found: {shared}");

            string baseName = Path.GetFileNameWithoutExtension(shared);
            bool hasAnchor = File.Exists(Path.Combine(localsSharedDir, $"{baseName}.cs")) ||
                             File.Exists(Path.Combine(localsSharedDir, $"{baseName}.Designer.cs"));

            if (!hasAnchor)
            {
                missingAnchors.Add($"Missing anchor class in Locals/Shared for {shared} (expected {baseName}.cs)");
            }
        }

        missingAnchors.ShouldBeEmpty();
    }

    [Test]
    public void All_Touched_Razor_Files_Should_Have_Zero_Literal_Text_Between_Tags()
    {
        string pagesDir = Path.Combine(_ersatzTvDir, "Pages");
        string sharedDir = Path.Combine(_ersatzTvDir, "Shared");

        var allFiles = TouchedPages.Select(p => Path.Combine(pagesDir, p))
            .Concat(TouchedShared.Select(s => Path.Combine(sharedDir, s)))
            .ToList();

        var literalViolations = new List<string>();
        var tagRegex = new Regex(@">([^<@]+)<", RegexOptions.Compiled);

        foreach (string file in allFiles)
        {
            string fileName = Path.GetFileName(file);
            string[] lines = File.ReadAllLines(file);
            var inCodeBlock = false;

            for (var i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                string trimmed = line.Trim();

                if (trimmed.StartsWith("@code {"))
                {
                    inCodeBlock = true;
                }

                if (inCodeBlock)
                {
                    continue;
                }

                if (trimmed.StartsWith("@*") || trimmed.StartsWith("<!--"))
                {
                    continue;
                }

                MatchCollection matches = tagRegex.Matches(line);
                foreach (Match m in matches)
                {
                    string inner = m.Groups[1].Value.Trim();

                    // Ignore whitespace or purely numeric/punctuation symbols
                    if (string.IsNullOrWhiteSpace(inner) ||
                        Regex.IsMatch(inner, @"^[\s\d\.,:;_\-\+\*/\\#\(\)\[\]\{\}\|\&=""'`!?~^%$@]*$"))
                    {
                        continue;
                    }

                    // Ignore C# lambda parameter closures e.g. "(x => decimal.Parse(...))"
                    if (Regex.IsMatch(inner, @"^[a-zA-Z0-9_\.]+\s*=>"))
                    {
                        continue;
                    }

                    literalViolations.Add($"{fileName} (line {i + 1}): >{inner}<");
                }
            }
        }

        literalViolations.ShouldBeEmpty();
    }
}
