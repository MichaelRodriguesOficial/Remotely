namespace Monitaris.Server.Auth;

/// <summary>
/// Permissão que uma chave de API precisa ter para chamar o endpoint (basta uma das listadas).
/// Vale junto com <see cref="ApiAuthorizationFilter"/>; chaves antigas, sem permissões gravadas, podem tudo.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class ApiScopeAttribute(params string[] scopes) : Attribute
{
    public string[] Scopes { get; } = scopes;
}
