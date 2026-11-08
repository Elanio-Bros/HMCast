using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ErsatzTV.Core;
using ErsatzTV.Core.Domain;
using LanguageExt;
using MediatR;

namespace ErsatzTV.Application.ScreenLayouts.Commands;

public record UploadScreenLayoutAsset(
    string FileName,
    Stream ContentStream,
    ScreenLayoutElementType Kind) : IRequest<Either<BaseError, string>>;

public class UploadScreenLayoutAssetHandler
    : IRequestHandler<UploadScreenLayoutAsset, Either<BaseError, string>>
{
    public async Task<Either<BaseError, string>> Handle(
        UploadScreenLayoutAsset request,
        CancellationToken cancellationToken)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(request.FileName) || request.ContentStream == null)
            {
                return BaseError.New("Arquivo inválido para upload.");
            }

            string ext = Path.GetExtension(request.FileName).ToLowerInvariant();
            if (request.Kind == ScreenLayoutElementType.Video)
            {
                if (ext != ".mp4" && ext != ".webm" && ext != ".mkv" && ext != ".mov")
                {
                    return BaseError.New("Formato de vídeo não suportado. Utilize MP4 ou WebM.");
                }
            }
            else if (request.Kind == ScreenLayoutElementType.Image)
            {
                if (ext != ".png" && ext != ".jpg" && ext != ".jpeg" && ext != ".webp" && ext != ".gif" && ext != ".svg" && ext != ".bmp")
                {
                    return BaseError.New("Formato de imagem não suportado. Utilize PNG, JPG, WebP ou GIF.");
                }
            }

            Directory.CreateDirectory(FileSystemLayout.ScreenLayoutCacheFolder);

            string safeFileName = $"{Guid.NewGuid():N}_{Path.GetFileName(request.FileName)}";
            string targetPath = Path.Combine(FileSystemLayout.ScreenLayoutCacheFolder, safeFileName);

            await using (var fileStream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await request.ContentStream.CopyToAsync(fileStream, cancellationToken);
            }

            return targetPath;
        }
        catch (Exception ex)
        {
            return BaseError.New($"Erro ao salvar arquivo de mídia: {ex.Message}");
        }
    }
}
