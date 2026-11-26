using System.IO.Abstractions;
using System.Runtime.InteropServices;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using ErsatzTV.Core.Interfaces.Repositories;

namespace ErsatzTV.Application.Streaming;

public abstract class NextChannelHandlerBase(
    IFileSystem fileSystem,
    IConfigElementRepository configElementRepository)
{
    protected IConfigElementRepository ConfigElementRepository => configElementRepository;

    protected async Task<Validation<BaseError, string>> ChannelBinaryMustExist(
        CancellationToken cancellationToken = default)
    {
        string executable = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? "ersatztv-channel.exe"
            : "ersatztv-channel";

        // 1. Banco de dados (ConfigElementKey.ChannelEnginePath)
        Option<string> maybeDbPath = await configElementRepository.GetValue<string>(
            ConfigElementKey.ChannelEnginePath,
            cancellationToken);

        foreach (string dbPath in maybeDbPath)
        {
            if (!string.IsNullOrWhiteSpace(dbPath))
            {
                string expandedDbPath = ReplaceTilde(dbPath.Trim());
                string binaryFromDb = fileSystem.Directory.Exists(expandedDbPath)
                    ? fileSystem.Path.Combine(expandedDbPath, executable)
                    : expandedDbPath;

                if (!fileSystem.File.Exists(binaryFromDb))
                {
                    return BaseError.New($"Channel engine binary does not exist at configured path: {binaryFromDb}");
                }

                return binaryFromDb;
            }
        }

        // 2. Variável de ambiente ETV_NEXT_FOLDER
        string envFolder = Environment.GetEnvironmentVariable("ETV_NEXT_FOLDER");
        if (!string.IsNullOrWhiteSpace(envFolder))
        {
            string expandedEnv = ReplaceTilde(envFolder.Trim());
            string binaryFromEnv = fileSystem.File.Exists(expandedEnv)
                ? expandedEnv
                : fileSystem.Path.Combine(expandedEnv, executable);

            if (!fileSystem.File.Exists(binaryFromEnv))
            {
                return BaseError.New($"Channel engine binary does not exist in ETV_NEXT_FOLDER: {binaryFromEnv}");
            }

            return binaryFromEnv;
        }

        // 3. AppContext.BaseDirectory como fallback de desenvolvimento
        string processFileName = Environment.ProcessPath ?? string.Empty;
        string processExecutable = Path.GetFileNameWithoutExtension(processFileName);
        string fallbackFolder = Path.GetDirectoryName(processFileName);
        if (string.IsNullOrWhiteSpace(fallbackFolder) ||
            "dotnet".Equals(processExecutable, StringComparison.OrdinalIgnoreCase))
        {
            fallbackFolder = AppContext.BaseDirectory;
        }

        string channelBinary = fileSystem.Path.Combine(ReplaceTilde(fallbackFolder), executable);
        if (!fileSystem.File.Exists(channelBinary))
        {
            return BaseError.New("ersatztv-channel binary does not exist!");
        }

        return channelBinary;
    }

    private string ReplaceTilde(string path)
    {
        if (!path.StartsWith('~'))
        {
            return path;
        }

        string userFolder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        switch (path)
        {
            case "~":
                return userFolder;
            case not null
                when path.Length == 2 &&
                     (path[1] == fileSystem.Path.DirectorySeparatorChar ||
                      path[1] == fileSystem.Path.AltDirectorySeparatorChar):
                return userFolder + fileSystem.Path.DirectorySeparatorChar;
            default:
                return fileSystem.Path.Combine(userFolder, path[2..]);
        }
    }
}
