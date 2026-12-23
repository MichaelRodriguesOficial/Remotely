namespace Monitaris.Server.Components.Devices;

/// <summary>Onde o <see cref="DeviceActions"/> aparece: muda o tamanho dos botões, não as ações.</summary>
public enum DeviceActionsVariant
{
    /// <summary>Cartão: "Conectar", chat, visualizar e "...".</summary>
    Card,

    /// <summary>Linha de tabela (Inventário e Diagnóstico): conectar e "...", só ícones.</summary>
    Row,

    /// <summary>Cabeçalho da janela do computador: botões com texto e "Mais".</summary>
    Header
}
