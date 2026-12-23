using Monitaris.Shared.Enums;
using Monitaris.Shared.Models;

namespace Monitaris.Server.Models.Messages;

public record PowerShellCompletionsMessage(PwshCommandCompletion Completion, CompletionIntent Intent);