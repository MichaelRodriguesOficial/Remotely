namespace Remotely.Shared.Protocol;

/// <summary>
/// Endereço da página do visualizador. O servidor monta, a página lê (Server/wwwroot/src/Contracts.ts, ViewerQuery).
/// </summary>
public static class ViewerUrl
{
    public const string Path = "/Viewer";

    public static class Keys
    {
        public const string Mode = "mode";
        public const string SessionId = "sessionId";
        public const string AccessKey = "accessKey";
        public const string ViewOnly = "viewonly";
        public const string RequesterName = "requesterName";
    }

    /// <summary>Acesso sem o usuário digitar código (pelo painel ou pela API).</summary>
    public static string Unattended(Guid sessionId, string accessKey, bool viewOnly) =>
        $"{Path}?{Keys.Mode}=Unattended" +
        $"&{Keys.SessionId}={sessionId}" +
        $"&{Keys.AccessKey}={Uri.EscapeDataString(accessKey)}" +
        $"&{Keys.ViewOnly}={(viewOnly ? "true" : "false")}";
}
