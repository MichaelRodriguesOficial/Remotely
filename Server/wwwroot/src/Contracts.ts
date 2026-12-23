// Valores combinados com o servidor e o app do computador remoto (C#).
// Cada um tem o par em Shared (ChatLimits, Monitaris.Shared.Protocol, DtoChunker);
// o teste WireContractTests confere que continuam iguais.

/** Chat: tamanho máximo de cada anexo (ChatLimits.MaxAttachmentBytes). */
export const ChatMaxAttachmentBytes = 25 * 1024 * 1024;
/** Chat: anexos por mensagem (ChatLimits.MaxAttachmentsPerMessage). */
export const ChatMaxAttachments = 10;
/** Chat: caracteres por mensagem (ChatLimits.MaxTextLength). */
export const ChatMaxTextLength = 4000;

/** Chat: quanto tempo o "digitando..." fica na tela (ChatLimits.TypingVisibleFor). */
export const ChatTypingVisibleMs = 4500;

/** Anotação da sessão (TextLimits.SessionNote). */
export const SessionNoteMaxLength = 4000;

/** Pedaço máximo de cada mensagem pelo canal da tela (DtoChunker.DefaultChunkSize). */
export const DtoChunkSize = 50_000;

/** Pedaço de arquivo por mensagem: cabe num só pedaço do canal, com folga para o cabeçalho. */
export const FileSliceBytes = DtoChunkSize - 2_000;

/** O que fazer com a anotação no GLPI (GlpiModes). */
export const GlpiModes = { None: "none", Followup: "followup", Ticket: "ticket" } as const;
export type GlpiMode = typeof GlpiModes[keyof typeof GlpiModes];

/** Tela preta durante o acesso (PrivacyScreenModes). */
export const PrivacyScreenModes = { Allow: "Allow", Auto: "Auto", Deny: "Deny" } as const;

/** Parâmetros do endereço da página (ViewerUrl.Keys). */
export const ViewerQuery = {
    Mode: "mode",
    SessionId: "sessionId",
    AccessKey: "accessKey",
    ViewOnly: "viewonly",
    RequesterName: "requesterName",
    DeviceId: "deviceId"
} as const;

/** Endereço de acesso sem código (ViewerUrl.Unattended), relativo à página atual. */
export function UnattendedViewerQuery(sessionId: string, accessKey: string, viewOnly: boolean, deviceId?: string): string {
    return `?${ViewerQuery.Mode}=Unattended` +
        `&${ViewerQuery.SessionId}=${encodeURIComponent(sessionId)}` +
        `&${ViewerQuery.AccessKey}=${encodeURIComponent(accessKey)}` +
        `&${ViewerQuery.ViewOnly}=${viewOnly ? "true" : "false"}` +
        (deviceId ? `&${ViewerQuery.DeviceId}=${encodeURIComponent(deviceId)}` : "");
}
