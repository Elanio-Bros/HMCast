using System.ComponentModel.DataAnnotations.Schema;
using ErsatzTV.Core.Domain.Scheduling;

namespace ErsatzTV.Core.Domain;

public class Playout
{
    public int Id { get; set; }
    public int ChannelId { get; set; }
    public Channel Channel { get; set; }
    public int? ProgramScheduleId { get; set; }
    public ProgramSchedule ProgramSchedule { get; set; }
    public string ScheduleFile { get; set; }
    public List<ProgramScheduleAlternate> ProgramScheduleAlternates { get; set; }
    public PlayoutScheduleKind ScheduleKind { get; set; }

    // Fonte Universal Conectada
    public ProgramScheduleSourceKind SourceKind { get; set; }
    public int? SourceId { get; set; }

    // Chave de ativação geral
    public bool IsEnabled { get; set; } = true;

    // Física do Tempo
    public ChannelPlayoutMode PlayoutMode { get; set; }

    // Modos de Entrega para Fontes Diretas (D17)
    public PlayoutDeliveryMode DeliveryMode { get; set; } = PlayoutDeliveryMode.Loop;

    // Ordem de Reprodução para Fontes Diretas (D17)
    public PlayoutPlaybackOrder PlaybackOrder { get; set; } = PlayoutPlaybackOrder.Sequencial;

    // Fim da Janela de Exibição (D15)
    public PlayoutWindowEndBehavior WindowEndBehavior { get; set; } = PlayoutWindowEndBehavior.TerminarItemAtual;

    [NotMapped]
    public PlayoutWindowEndBehavior FimDaJanela
    {
        get => WindowEndBehavior;
        set => WindowEndBehavior = value;
    }

    // Conclusão de Playout PlayOnce (D19: nulo = não concluído)
    public DateTimeOffset? CompletedAt { get; set; }

    // Origem Pasta (D18)
    public int? FolderLibraryId { get; set; }
    public string Folder { get; set; }

    // Janela diária opcional no nível do Playout (D15)
    public TimeSpan? DailyStartTime { get; set; }
    public TimeSpan? DailyEndTime { get; set; }

    // Horizonte de Construção da Grade
    public int DaysToBuild { get; set; } = 2;

    // Vínculo opcional de ScreenLayout específico para este Playout
    public int? ScreenLayoutId { get; set; }
    public ScreenLayout ScreenLayout { get; set; }

    // Regras de Calendário e Vigência
    public PlayoutCalendarMode CalendarMode { get; set; } = PlayoutCalendarMode.SempreAtivo;
    public List<PlayoutCalendarRule> CalendarRules { get; set; } = new();

    public List<PlayoutItem> Items { get; set; }
    public List<PlayoutGap> Gaps { get; set; }
    public PlayoutAnchor Anchor { get; set; }
    public List<PlayoutProgramScheduleAnchor> ProgramScheduleAnchors { get; set; }
    public List<PlayoutScheduleItemFillGroupIndex> FillGroupIndices { get; set; }
    public ICollection<PlayoutHistory> PlayoutHistory { get; set; }
    public int Seed { get; set; }
    public TimeSpan? DailyRebuildTime { get; set; }
    public DateTimeOffset? OnDemandCheckpoint { get; set; }
    public PlayoutBuildStatus BuildStatus { get; set; }
}
