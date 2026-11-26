namespace ErsatzTV.Core.Next;

/// <summary>
/// Constantes de integração e versionamento de esquema com o motor de streaming (contrato ErsatzTV Next).
/// O binário externo que implementa este contrato (ex: ersatztv-channel)
/// exige estritamente esquemas sob o prefixo "https://ersatztv.org/...".
/// </summary>
public static class NextConstants
{
    /// <summary>
    /// Versão de referência do motor ErsatzTV Next compatível com este contrato.
    /// </summary>
    public const string PinnedNextTag = "v0.2.3-4834f8c3-develop";

    /// <summary>
    /// URI de versão de esquema para configuração de canal (ChannelConfig) aceita pelo Next.
    /// </summary>
    public const string ChannelConfigVersion = "https://ersatztv.org/channel/version/0.1.2";

    /// <summary>
    /// URI de versão de esquema para playout aceita pelo Next.
    /// </summary>
    public const string PlayoutVersion = "https://ersatztv.org/playout/version/0.0.7";
}
