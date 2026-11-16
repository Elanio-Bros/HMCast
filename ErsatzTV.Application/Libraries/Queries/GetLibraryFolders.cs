using System.Collections.Generic;
using MediatR;

namespace ErsatzTV.Application.Libraries;

public record GetLibraryFolders(int LibraryId) : IRequest<List<string>>;
