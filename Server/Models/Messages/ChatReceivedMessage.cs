using Monitaris.Shared.Models.Dtos;

namespace Monitaris.Server.Models.Messages;

public record ChatReceivedMessage(
    string DeviceId,
    string DeviceName,
    string MessageText,
    bool DidDisconnect = false,
    string Kind = ChatKinds.Message,
    string? MessageId = null,
    IReadOnlyList<ChatAttachmentDto>? Attachments = null,
    string? SenderName = null);
