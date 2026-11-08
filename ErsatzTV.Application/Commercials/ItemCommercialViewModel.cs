using ErsatzTV.Core.Domain;

namespace ErsatzTV.Application.Commercials;

public record ItemCommercialViewModel(
    int Id,
    int CommercialPresetId,
    string CommercialPresetName,
    CommercialBreakPlacement Placement);

public class ItemCommercialEditModel
{
    public ItemCommercialEditModel()
    {
    }

    public ItemCommercialEditModel(ItemCommercialViewModel vm)
    {
        Id = vm.Id;
        CommercialPresetId = vm.CommercialPresetId;
        CommercialPresetName = vm.CommercialPresetName;
        Placement = vm.Placement;
    }

    public int? Id { get; set; }
    public int CommercialPresetId { get; set; }
    public string CommercialPresetName { get; set; }
    public CommercialBreakPlacement Placement { get; set; }
}
