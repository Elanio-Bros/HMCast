using ErsatzTV.Core;
using LanguageExt;
using MediatR;

namespace ErsatzTV.Application.Libraries;

public record ScanFolder(int LibraryId, int FolderId) : IRequest<Either<BaseError, string>>;
