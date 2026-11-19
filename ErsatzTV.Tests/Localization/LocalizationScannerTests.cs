using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ErsatzTV.Services;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Tests.Localization;

[TestFixture]
public class LocalizationScannerTests
{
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
    public void All_Static_Localization_Keys_Used_In_Razor_And_CSharp_Must_Exist_In_Resx_Files()
    {
        Dictionary<string, ResxEntry> resxMap = LoadResxMap();
        List<string> missingErrors = ScanMissingKeys(resxMap);

        missingErrors.ShouldBeEmpty(
            $"Found {missingErrors.Count} missing localization keys:\n" +
            string.Join("\n", missingErrors));
    }

    [Test]
    public void Mutation_Test_Missing_Neutral_Key_Causes_Scan_Failure()
    {
        Dictionary<string, ResxEntry> resxMap = LoadResxMap();

        // Mutate by removing a known used key: "Btn_Close" from ChannelTimelineDialog neutral resx
        ResxEntry dialogEntry = resxMap["ChannelTimelineDialog"];
        dialogEntry.ShouldNotBeNull();
        dialogEntry.EnKeys.ShouldContain("Btn_Close");

        var mutatedEnKeys = new HashSet<string>(dialogEntry.EnKeys, StringComparer.Ordinal);
        mutatedEnKeys.Remove("Btn_Close");

        var mutatedMap = new Dictionary<string, ResxEntry>(resxMap, StringComparer.OrdinalIgnoreCase);
        var mutatedEntry = new ResxEntry(mutatedEnKeys, dialogEntry.PtKeys, dialogEntry.EnPath, dialogEntry.PtPath);
        mutatedMap["ChannelTimelineDialog"] = mutatedEntry;
        mutatedMap["Shared.ChannelTimelineDialog"] = mutatedEntry;
        mutatedMap["ErsatzTV.Locals.Shared.ChannelTimelineDialog"] = mutatedEntry;

        List<string> errors = ScanMissingKeys(mutatedMap);

        errors.ShouldNotBeEmpty("Scanner must fail when a used key is missing from neutral resx");
        errors.Any(e => e.Contains("Btn_Close", StringComparison.OrdinalIgnoreCase)).ShouldBeTrue(
            $"Expected failure message to mention 'Btn_Close', but got:\n{string.Join("\n", errors)}");
    }

    [Test]
    public void Mutation_Test_Missing_PtBr_Key_Causes_Scan_Failure()
    {
        Dictionary<string, ResxEntry> resxMap = LoadResxMap();

        // Mutate by removing "Title_ChannelTimeline" from pt-br resx
        ResxEntry dialogEntry = resxMap["ChannelTimelineDialog"];
        dialogEntry.ShouldNotBeNull();
        dialogEntry.PtKeys.ShouldContain("Title_ChannelTimeline");

        var mutatedPtKeys = new HashSet<string>(dialogEntry.PtKeys, StringComparer.Ordinal);
        mutatedPtKeys.Remove("Title_ChannelTimeline");

        var mutatedMap = new Dictionary<string, ResxEntry>(resxMap, StringComparer.OrdinalIgnoreCase);
        var mutatedEntry = new ResxEntry(dialogEntry.EnKeys, mutatedPtKeys, dialogEntry.EnPath, dialogEntry.PtPath);
        mutatedMap["ChannelTimelineDialog"] = mutatedEntry;
        mutatedMap["Shared.ChannelTimelineDialog"] = mutatedEntry;
        mutatedMap["ErsatzTV.Locals.Shared.ChannelTimelineDialog"] = mutatedEntry;

        List<string> errors = ScanMissingKeys(mutatedMap);

        errors.ShouldNotBeEmpty("Scanner must fail when a used key is missing from pt-br resx");
        errors.Any(e => e.Contains("Title_ChannelTimeline", StringComparison.OrdinalIgnoreCase)).ShouldBeTrue(
            $"Expected failure message to mention 'Title_ChannelTimeline', but got:\n{string.Join("\n", errors)}");
    }

    [Test]
    public void No_Visible_Key_Prefixes_Leak_In_Razor_Files()
    {
        string[] razorFiles = Directory.GetFiles(_ersatzTvDir, "*.razor", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                        !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .ToArray();

        var leakedErrors = new List<string>();
        var prefixRegex = new Regex(@"\b(Btn_|Title_|Label_)[A-Za-z0-9_]+", RegexOptions.Compiled);

        foreach (string file in razorFiles)
        {
            string relPath = Path.GetRelativePath(_ersatzTvDir, file);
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

                foreach (Match m in prefixRegex.Matches(line))
                {
                    string matchStr = m.Value;
                    bool isInsideLoc = Regex.IsMatch(
                        line,
                        @"(?:Loc|StringLocalizer|CommonLoc|MainLayoutLoc|_localizer|localizer|loc)\??\s*\[\s*""[^""]*" + Regex.Escape(matchStr) + @"""");

                    if (!isInsideLoc)
                    {
                        leakedErrors.Add($"{relPath} (line {i + 1}): Leaked key '{matchStr}' outside @Loc in: {trimmed}");
                    }
                }
            }
        }

        leakedErrors.ShouldBeEmpty(
            $"Found {leakedErrors.Count} leaked key prefix occurrences outside @Loc:\n" +
            string.Join("\n", leakedErrors));
    }

    [Test]
    public void DevelopmentLoggingStringLocalizer_Logs_Warning_When_Key_Not_Found()
    {
        var testLogger = new TestLogger();
        var innerLocalizer = Substitute.For<IStringLocalizer>();

        innerLocalizer["ExistingKey"].Returns(new LocalizedString("ExistingKey", "Value", resourceNotFound: false));
        innerLocalizer["MissingKey"].Returns(new LocalizedString("MissingKey", "MissingKey", resourceNotFound: true));
        innerLocalizer["MissingFormatKey", Arg.Any<object[]>()].Returns(new LocalizedString("MissingFormatKey", "MissingFormatKey", resourceNotFound: true));

        var loggingLocalizer = new DevelopmentLoggingStringLocalizer(innerLocalizer, testLogger, "TestResource");

        // Access existing key -> should not log warning
        LocalizedString existingResult = loggingLocalizer["ExistingKey"];
        existingResult.Value.ShouldBe("Value");
        testLogger.Warnings.ShouldBeEmpty();

        // Access missing key -> should log warning
        LocalizedString missingResult = loggingLocalizer["MissingKey"];
        missingResult.Value.ShouldBe("MissingKey");
        testLogger.Warnings.Count.ShouldBe(1);
        testLogger.Warnings[0].ShouldContain("MissingKey");
        testLogger.Warnings[0].ShouldContain("TestResource");

        // Access missing formatted key -> should log second warning
        LocalizedString missingFormatResult = loggingLocalizer["MissingFormatKey", "arg1"];
        missingFormatResult.Value.ShouldBe("MissingFormatKey");
        testLogger.Warnings.Count.ShouldBe(2);
        testLogger.Warnings[1].ShouldContain("MissingFormatKey");
    }

    private record ResxEntry(HashSet<string> EnKeys, HashSet<string> PtKeys, string EnPath, string PtPath);

    private Dictionary<string, ResxEntry> LoadResxMap()
    {
        string localsDir = Path.Combine(_ersatzTvDir, "Locals");
        var resxMap = new Dictionary<string, ResxEntry>(StringComparer.OrdinalIgnoreCase);

        string[] neutralFiles = Directory.GetFiles(localsDir, "*.resx", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".pt-br.resx", StringComparison.OrdinalIgnoreCase) &&
                        !f.EndsWith(".pl.resx", StringComparison.OrdinalIgnoreCase) &&
                        !Path.GetFileName(f).Equals("Resources.resx", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        foreach (string enPath in neutralFiles)
        {
            string ptPath = Path.ChangeExtension(enPath, null) + ".pt-br.resx";
            string baseName = Path.GetFileNameWithoutExtension(enPath);
            string folder = Path.GetFileName(Path.GetDirectoryName(enPath) ?? string.Empty);

            HashSet<string> enKeys = LoadKeys(enPath);
            HashSet<string> ptKeys = File.Exists(ptPath) ? LoadKeys(ptPath) : new HashSet<string>();

            var entry = new ResxEntry(enKeys, ptKeys, enPath, ptPath);

            resxMap[baseName] = entry;

            if (!string.IsNullOrEmpty(folder))
            {
                resxMap[$"{folder}.{baseName}"] = entry;
                resxMap[$"ErsatzTV.Locals.{folder}.{baseName}"] = entry;
                resxMap[$"Locals.{folder}.{baseName}"] = entry;
            }

            if (baseName.Equals("Dashboard", StringComparison.OrdinalIgnoreCase))
            {
                resxMap["Index"] = entry;
                resxMap["Pages.Index"] = entry;
                resxMap["ErsatzTV.Locals.Pages.Index"] = entry;
            }
        }

        return resxMap;
    }

    private static HashSet<string> LoadKeys(string filePath)
    {
        var doc = XDocument.Load(filePath);
        return doc.Descendants("data")
            .Select(d => d.Attribute("name")?.Value)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .ToHashSet(StringComparer.Ordinal);
    }

    private List<string> ScanMissingKeys(Dictionary<string, ResxEntry> resxMap)
    {
        var missingErrors = new List<string>();

        string[] codeFiles = Directory.GetFiles(_ersatzTvDir, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".razor", StringComparison.OrdinalIgnoreCase) ||
                         f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) &&
                        !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                        !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                        !f.Contains($"{Path.DirectorySeparatorChar}Locals{Path.DirectorySeparatorChar}"))
            .ToArray();

        var injectRegex = new Regex(@"@?inject\s+IStringLocalizer<(?<type>[^>]+)>\s+(?<var>[A-Za-z0-9_]+)", RegexOptions.Compiled);
        var fieldRegex = new Regex(@"IStringLocalizer<(?<type>[^>]+)>\s+(?<var>[A-Za-z0-9_]+)", RegexOptions.Compiled);
        var genericLocRegex = new Regex(@"(?<![A-Za-z0-9_])@?(?<var>Loc|CommonLoc|MainLayoutLoc|StringLocalizer)\s*\[\s*""(?<key>[^""]+)""", RegexOptions.Compiled);

        foreach (string file in codeFiles)
        {
            string content = File.ReadAllText(file);
            string relPath = Path.GetRelativePath(_ersatzTvDir, file);
            string fileName = Path.GetFileName(file);

            var localizers = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (Match m in injectRegex.Matches(content))
            {
                localizers[m.Groups["var"].Value] = m.Groups["type"].Value.Trim();
            }

            foreach (Match m in fieldRegex.Matches(content))
            {
                string varName = m.Groups["var"].Value;
                if (!localizers.ContainsKey(varName))
                {
                    localizers[varName] = m.Groups["type"].Value.Trim();
                }
            }

            if (fileName.Equals("PlayoutDisplayFormatter.cs", StringComparison.OrdinalIgnoreCase))
            {
                localizers["loc"] = "ErsatzTV.Locals.Pages.Playouts";
            }

            List<string> sortedVars = localizers.Keys.OrderByDescending(k => k.Length).ToList();

            foreach (string varName in sortedVars)
            {
                string typeName = localizers[varName];
                var keyUsageRegex = new Regex(@$"(?<![A-Za-z0-9_])(?:@?{Regex.Escape(varName)})\??\s*\[\s*""(?<key>[^""]+)""", RegexOptions.Compiled);

                foreach (Match match in keyUsageRegex.Matches(content))
                {
                    string key = match.Groups["key"].Value;

                    if (!resxMap.TryGetValue(typeName, out ResxEntry? entry))
                    {
                        string bare = typeName.Split('.').Last();
                        resxMap.TryGetValue(bare, out entry);
                    }

                    if (entry == null)
                    {
                        missingErrors.Add($"{relPath}: Anchor type '{typeName}' for localizer '{varName}' was not found in resx map.");
                        continue;
                    }

                    bool hasEn = entry.EnKeys.Contains(key);
                    bool hasPt = entry.PtKeys.Contains(key);

                    if (!hasEn || !hasPt)
                    {
                        string missingIn = (!hasEn && !hasPt) ? "both EN and pt-br" : (!hasEn ? "EN" : "pt-br");
                        missingErrors.Add($"{relPath}: Key '{key}' ({varName} <{typeName}>) missing in {missingIn}.");
                    }
                }
            }

            foreach (Match match in genericLocRegex.Matches(content))
            {
                string varName = match.Groups["var"].Value;
                string key = match.Groups["key"].Value;
                if (!localizers.ContainsKey(varName))
                {
                    missingErrors.Add($"{relPath}: Uses localizer '{varName}' with key '{key}', but '{varName}' is not injected in this file.");
                }
            }
        }

        return missingErrors;
    }

    private class TestLogger : ILogger
    {
        public List<string> Warnings { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Add(formatter(state, exception));
            }
        }
    }
}
