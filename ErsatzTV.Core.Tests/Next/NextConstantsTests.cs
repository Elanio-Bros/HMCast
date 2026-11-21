using System.IO;
using ErsatzTV.Core.Next;
using ErsatzTV.Infrastructure.Scheduling;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Core.Tests.Next;

[TestFixture]
public class NextConstantsTests
{
    private const string ExpectedChannelConfigVersion = "https://ersatztv.org/channel/version/0.1.2";
    private const string ExpectedPlayoutVersion = "https://ersatztv.org/playout/version/0.0.7";
    private const string ExpectedPinnedTag = "v0.2.3-4834f8c3-develop";

    [Test]
    public void ChannelConfigVersion_ShouldMatchExpectedNextSchemaUri()
    {
        NextConstants.ChannelConfigVersion.ShouldBe(ExpectedChannelConfigVersion);
    }

    [Test]
    public void PlayoutVersion_ShouldMatchExpectedNextSchemaUri()
    {
        NextConstants.PlayoutVersion.ShouldBe(ExpectedPlayoutVersion);
    }

    [Test]
    public void SchemaVersions_ShouldNotContainHmcastPrefix()
    {
        NextConstants.ChannelConfigVersion.ShouldNotContain("hmcast.tv");
        NextConstants.PlayoutVersion.ShouldNotContain("hmcast.tv");
        NextConstants.ChannelConfigVersion.ShouldStartWith("https://ersatztv.org/");
        NextConstants.PlayoutVersion.ShouldStartWith("https://ersatztv.org/");
    }

    [Test]
    public void PinnedNextTag_ShouldMatchExpectedPinnedTag()
    {
        NextConstants.PinnedNextTag.ShouldBe(ExpectedPinnedTag);

        // Se o arquivo .github/next-tag estiver acessível (ex: executando a partir do repositório), valida paridade
        string currentDir = TestContext.CurrentContext.TestDirectory;
        DirectoryInfo dir = new DirectoryInfo(currentDir);
        string tagPath = null;
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, ".github", "next-tag");
            if (File.Exists(candidate))
            {
                tagPath = candidate;
                break;
            }
            dir = dir.Parent;
        }

        if (tagPath != null)
        {
            string tagFromFile = File.ReadAllText(tagPath).Trim();
            NextConstants.PinnedNextTag.ShouldBe(tagFromFile);
        }
    }

    [Test]
    public void PlayoutItemConverter_ShouldDelegateToCentralizedConstants()
    {
        PlayoutItemConverter.PlayoutVersion.ShouldBe(NextConstants.PlayoutVersion);
    }
}
