using System.Runtime.Serialization;

namespace Monitaris.Shared.Models.Dtos;

[DataContract]
public enum DtoType
{
    [EnumMember]
    ScreenData = 1,
    [EnumMember]
    ScreenSize = 2,
    [EnumMember]
    ClipboardText = 4,
    [EnumMember]
    AudioSample = 5,
    [EnumMember]
    CursorChange = 6,
    [EnumMember]
    SelectScreen = 7,
    [EnumMember]
    MouseMove = 8,
    [EnumMember]
    MouseDown = 9,
    [EnumMember]
    MouseUp = 10,
    [EnumMember]
    Tap = 11,
    [EnumMember]
    MouseWheel = 12,
    [EnumMember]
    KeyDown = 13,
    [EnumMember]
    KeyUp = 14,
    [EnumMember]
    CtrlAltDel = 15,
    [EnumMember]
    ToggleAudio = 17,
    [EnumMember]
    ToggleBlockInput = 18,
    [EnumMember]
    TextTransfer = 19,
    [EnumMember]
    KeyPress = 20,
    [EnumMember]
    File = 22,
    [EnumMember]
    WindowsSessions = 23,
    [EnumMember]
    SetKeyStatesUp = 24,
    [EnumMember]
    FrameReceived = 25,
    [EnumMember]
    OpenFileTransferWindow = 27,
    [EnumMember]
    SessionMetrics = 28,
    /// <summary>Visualizador pede as pastas de um caminho do computador (escolher onde salvar).</summary>
    [EnumMember]
    FolderListRequest = 29,
    [EnumMember]
    FolderList = 30,
    /// <summary>O computador avisa onde salvou um arquivo enviado pelo visualizador.</summary>
    [EnumMember]
    FileSaved = 31,
    /// <summary>O usuário copiou arquivos no computador remoto (o técnico pode baixar).</summary>
    [EnumMember]
    ClipboardFiles = 32,
    /// <summary>Visualizador pede arquivos do computador remoto.</summary>
    [EnumMember]
    DownloadFilesRequest = 33,
    /// <summary>Liga/desliga a tela preta no computador remoto.</summary>
    [EnumMember]
    TogglePrivacyScreen = 34,
    /// <summary>Estado da tela preta (ligada, sem suporte...), do computador para o visualizador.</summary>
    [EnumMember]
    PrivacyScreenState = 35,
    /// <summary>Mensagem do chat da sessão (nos dois sentidos).</summary>
    [EnumMember]
    ChatMessage = 36,
    /// <summary>Chat: a outra pessoa está digitando.</summary>
    [EnumMember]
    ChatTyping = 37,
    /// <summary>Chat: mensagens lidas até MessageId.</summary>
    [EnumMember]
    ChatRead = 38,
    /// <summary>Visualizador pede o formato da imagem (JPEG ou H.264) ou um quadro-chave.</summary>
    [EnumMember]
    VideoCodec = 39,
    /// <summary>Computador informa o formato em uso (e por que voltou para JPEG).</summary>
    [EnumMember]
    VideoCodecState = 40
}
