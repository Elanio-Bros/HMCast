using System.Threading.Tasks;
using ErsatzTV.Core.Domain;

namespace ErsatzTV.Core.Interfaces.Rendering;

public interface IScreenLayoutPngRenderer
{
    Task<string> RenderTextElement(ScreenLayoutElement element, int width, int height);
    Task<string> RenderCustomPage(ScreenLayoutElement element, int width, int height);
}
