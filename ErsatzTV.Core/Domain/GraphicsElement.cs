namespace ErsatzTV.Core.Domain;

public class GraphicsElement
{
    public int Id { get; set; }
    public string Path { get; set; }
    public string Name { get; set; }
    public GraphicsElementKind Kind { get; set; }

    // for unit testing
    public override string ToString() => Path;
}
