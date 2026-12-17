using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.SignalR;
using Remotely.Server.Hubs;
using Remotely.Server.Models;
using Remotely.Server.Services;
using Remotely.Shared.Entities;
using Remotely.Shared.Enums;
using Remotely.Shared.Interfaces;
using System.Net;
using Microsoft.JSInterop;

namespace Remotely.Server.Components.Pages;

public partial class ServerConfig : AuthComponentBase, IAsyncDisposable
{
    private readonly CancellationTokenSource _refreshCts = new();
    private ServerInfo? _serverInfo;
    private List<OrganizationSummary> _orgSummaries = [];
    private int _myProfiles;
    private IReadOnlyList<ServerResourceSample> _history = [];

    [Inject]
    public required IServerResources ServerResources { get; init; }

    [Inject]
    public required IJsInterop JsInterop { get; init; }

    [Inject]
    public required Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Identity.IdentityOptions> IdentityOptions { get; init; }

    private readonly List<RemotelyUser> _userList = new();
    private string? _alertMessage;
    private string? _bannedDeviceSelected;
    private string? _bannedDeviceToAdd;

    private string? _knownProxySelected;
    private string? _knownProxyToAdd;

    private bool _showAdminsOnly;
    private bool _showMyOrgAdminsOnly = true;
    private string? _trustedCorsOriginSelected;
    private string? _trustedCorsOriginToAdd;

    [Inject]
    public required ICircuitManager CircuitManager { get; init; }

    [Inject]
    public required IDataService DataService { get; init; }

    [Inject]
    public required IEmailSenderEx EmailSender { get; init; }

    [Inject]
    public required IModalService ModalService { get; init; }

    [Inject]
    public required IAgentHubSessionCache ServiceSessionCache { get; init; }

    [Inject]
    public required IToastService ToastService { get; init; }

    [Inject]
    public required IAgentUpdater AgentUpdater { get; init; }

    [Inject]
    public required ILogger<ServerConfig> Logger { get; init; }

    [Inject]
    public required Remotely.Server.Services.Audit.IAuditLog AuditLog { get; init; }

    private sealed record SettingsSection(string Id, string Title, string Icon, string Group, string Keywords, bool IsForm = true);

    /// <summary>Seções da página, na ordem do menu. As palavras ajudam a busca a achar a opção pelo nome.</summary>
    private static readonly SettingsSection[] Sections =
    [
        new("visao-geral", "Visão geral", "fa-solid fa-gauge", "Servidor", "dispositivos online agentes desatualizados atualizar usuários conectados", IsForm: false),
        new("geral", "Geral", "fa-solid fa-sliders", "Servidor", "mensagem do dia tema nome do usuário organizações retenção dados atualizar agentes sozinho simultâneas"),
        new("administradores", "Administradores", "fa-solid fa-user-gear", "Servidor", "administradores do servidor usuários", IsForm: false),
        new("seguranca", "Segurança", "fa-solid fa-shield-halved", "Segurança", "duas etapas 2fa login controle remoto api https hsts chave agentes senha política tamanho maiúscula minúscula número símbolo validade vencer bloqueio tentativas"),
        new("banidos", "Dispositivos banidos", "fa-solid fa-ban", "Segurança", "banir bloquear id nome ip"),
        new("rede", "Rede e registros", "fa-solid fa-network-wired", "Segurança", "proxies cors origens http requisições log eventos windows"),
        new("acesso-remoto", "Acesso remoto", "fa-solid fa-desktop", "Acesso remoto", "aceite usuário segundos sessão parada minutos avisar e-mail webhook gravar sessões conexão direta webrtc p2p stun turn coturn"),
        new("glpi", "GLPI", "fa-solid fa-ticket", "Integrações", "glpi endereço app-token token usuário chamado"),
        new("email", "E-mail (SMTP)", "fa-solid fa-envelope", "Integrações", "smtp e-mail remetente servidor porta domínio usuário senha certificado testar"),
        new("conformidade", "Conformidade", "fa-solid fa-clipboard-check", "Recursos", "bitlocker chaves recuperação"),
        new("localizacao", "Localização", "fa-solid fa-location-dot", "Recursos", "endereço posição ip mapa"),
        new("diagnostico", "Diagnóstico agendado", "fa-solid fa-stethoscope", "Recursos", "diagnóstico agendado repetir dias horário comercial")
    ];

    private string _section = "visao-geral";
    private string? _search;
    private string _snapshot = string.Empty;

    [SupplyParameterFromQuery(Name = "secao")]
    public string? SectionFromQuery { get; set; }

    private bool IsSearching => !string.IsNullOrWhiteSpace(_search);

    private bool Matches(SettingsSection section)
    {
        if (!IsSearching)
        {
            return true;
        }
        var term = Fold(_search!.Trim());
        return Fold(section.Title).Contains(term) || Fold(section.Keywords).Contains(term);
    }

    private bool IsVisible(string id)
    {
        var section = Sections.First(x => x.Id == id);
        return IsSearching ? Matches(section) : id == _section;
    }

    /// <summary>A barra de salvar só aparece quando há opções do formulário na tela.</summary>
    private bool ShowsForm => Sections.Any(x => x.IsForm && IsVisible(x.Id));

    private bool IsDirty => _snapshot.Length > 0 && System.Text.Json.JsonSerializer.Serialize(Input) != _snapshot;

    private void SelectSection(string id)
    {
        _section = id;
        _search = null;
    }

    private async Task Discard()
    {
        Input = await DataService.GetSettings();
        TakeSnapshot();
    }

    private static List<string> ChangedSettings(string before, string after)
    {
        if (string.IsNullOrEmpty(before))
        {
            return [];
        }
        using var a = System.Text.Json.JsonDocument.Parse(before);
        using var b = System.Text.Json.JsonDocument.Parse(after);
        var old = a.RootElement.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetRawText());
        return b.RootElement.EnumerateObject()
            .Where(x => !old.TryGetValue(x.Name, out var value) || value != x.Value.GetRawText())
            .Select(x => x.Name)
            .ToList();
    }

    private void GenerateTurnSecret() =>
        Input.RtcTurnSecret = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    private void TakeSnapshot() => _snapshot = System.Text.Json.JsonSerializer.Serialize(Input);

    /// <summary>Sem acento e em minúsculas, para "seguranca" achar "Segurança".</summary>
    private static string Fold(string text)
    {
        var normalized = text.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        return new string(normalized.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
    }

    private SettingsModel Input { get; set; } = new();
    private IReadOnlyList<string> OutdatedDevices => AgentUpdater.GetOutdatedOnlineDeviceIds();
    private int TotalDevices => DataService.GetTotalDevices();

    private IEnumerable<RemotelyUser> UserList
    {
        get
        {
            if (User is null)
            {
                return [];
            }

            EnsureUserSet();

            return _userList.Where(x =>
                (!_showAdminsOnly || x.IsServerAdmin) &&
                (!_showMyOrgAdminsOnly || x.OrganizationID == User.OrganizationID));
        }
    }

    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();
        EnsureUserSet();
        if (!User.IsServerAdmin)
        {
            return;
        }

        Input = await DataService.GetSettings();
        TakeSnapshot();
        if (Sections.Any(x => x.Id == SectionFromQuery))
        {
            _section = SectionFromQuery!;
        }

        _userList.AddRange(DataService.GetAllUsersForServer().OrderBy(x => x.UserName));
        _devicesWithoutKey = await DataService.CountDevicesWithoutAgentKey();
        await LoadOrganizations();

        _history = ServerResources.History;
        _serverInfo = await ServerResources.GetInfo();
        _ = RefreshResourcesLoop(_refreshCts.Token);
    }

    private async Task LoadOrganizations()
    {
        _orgSummaries = await DataService.GetOrganizationSummaries();
        if (User is not null)
        {
            _myProfiles = AccessProfiles.GetProfiles(User.OrganizationID).Count;
        }
    }

    private bool _deletingOrg;

    [Inject]
    public required IConfirmService ConfirmService { get; init; }

    [Inject]
    public required IOrganizationRemover OrganizationRemover { get; init; }

    [Inject]
    public required IJSRuntime JsRuntime { get; init; }

    /// <summary>Exclui a organização inteira (só SuperAdmin). Pede o nome digitado para confirmar.</summary>
    private async Task DeleteOrganization(OrganizationSummary org)
    {
        EnsureUserSet();
        if (!User.IsServerAdmin || _deletingOrg)
        {
            return;
        }

        var mine = org.Id == User.OrganizationID;
        var message =
            $"Apaga para sempre {org.Devices} computador(es), {org.Users} usuário(s), {org.DeviceGroups} grupo(s), scripts, tags, " +
            "políticas, monitoramento, histórico e personalização. O agente se desinstala de todos os computadores: " +
            "os online na hora, os desligados quando voltarem a conectar. " +
            (mine ? "ESTA É A SUA ORGANIZAÇÃO: a sua conta também será apagada e você sai do painel. " : "") +
            $"Não dá para desfazer. Para confirmar, digite o nome: {org.Name}";
        var confirm = await ConfirmService.Ask(new ConfirmOptions($"Excluir a organização \"{org.Name}\"?", message, "Excluir tudo",
            Danger: true, Icon: "fa-solid fa-triangle-exclamation") { InputLabel = "Nome da organização", InputValue = string.Empty });
        if (!confirm.Confirmed)
        {
            return;
        }
        if (!string.Equals(confirm.Text?.Trim(), org.Name, StringComparison.Ordinal))
        {
            ToastService.ShowToast2("O nome não confere. Nada foi excluído.", Enums.ToastType.Warning);
            return;
        }

        _deletingOrg = true;
        try
        {
            var result = await OrganizationRemover.Remove(org.Id, User);
            if (!result.IsSuccess)
            {
                ToastService.ShowToast2(result.Reason, Enums.ToastType.Error);
                await LoadOrganizations();
                return;
            }

            if (mine)
            {
                // A conta de quem excluiu foi junto: sai do painel.
                await JsRuntime.InvokeVoidAsync("remotelySubmitForm", "org-deleted-logout");
                return;
            }

            ToastService.ShowToast2($"\"{org.Name}\" excluída. {result.Value} agente(s) vão se desinstalar.", Enums.ToastType.Success);
            await LoadOrganizations();
        }
        finally
        {
            _deletingOrg = false;
        }
    }

    private async Task SetDefaultOrganization(OrganizationSummary org)
    {
        EnsureUserSet();
        if (!User.IsServerAdmin)
        {
            return;
        }
        var confirmed = await JsInterop.Confirm(new ConfirmOptions("Organização padrão",
            $"\"{org.Name}\" passa a receber os clientes de suporte baixados sem login e a emprestar a personalização quando o cliente não souber de qual organização é.",
            "Tornar padrão", Icon: "fa-solid fa-star"));
        if (!confirmed)
        {
            return;
        }
        await DataService.SetIsDefaultOrganization(org.Id, true);
        await AuditLog.Record(org.Id, User.UserName, Remotely.Shared.Models.AuditAreas.Organization, "Definiu como organização padrão do servidor", org.Name);
        await LoadOrganizations();
        ToastService.ShowToast2($"\"{org.Name}\" agora é a organização padrão.", Enums.ToastType.Success);
    }

    /// <summary>Atualiza os gráficos a cada 10 s enquanto a visão geral está aberta.</summary>
    private async Task RefreshResourcesLoop(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        var ticks = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                if (_section != "visao-geral" || IsSearching)
                {
                    continue;
                }
                _history = ServerResources.History;
                // A ficha (banco, disco) muda devagar: relê a cada minuto.
                if (++ticks % 6 == 0)
                {
                    _serverInfo = await ServerResources.GetInfo();
                }
                await InvokeAsync(StateHasChanged);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "Parou a atualização dos recursos do servidor.");
        }
    }

    public ValueTask DisposeAsync()
    {
        _refreshCts.Cancel();
        _refreshCts.Dispose();
        Dispose();
        return ValueTask.CompletedTask;
    }

    private static readonly (Theme Theme, string Label, string Description)[] ServerThemeChoices =
    [
        (Theme.Light, "Claro", "Fundo claro."),
        (Theme.Dark, "Escuro", "Fundo escuro."),
        (Theme.System, "Padrão do sistema", "Segue o claro/escuro do computador ou celular de cada pessoa.")
    ];

    /// <summary>Quantos minutos o histórico cobre (logo após reiniciar, menos de 30).</summary>
    private int HistoryMinutes => _history.Count < 2
        ? 1
        : Math.Max(1, (int)Math.Ceiling((_history[^1].Time - _history[0].Time).TotalMinutes));

    private static string Bytes(long? bytes)
    {
        if (bytes is not { } value)
        {
            return "—";
        }
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = value;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return $"{size:0.#} {units[unit]}";
    }

    private static string Uptime(DateTimeOffset startedAt)
    {
        var span = DateTimeOffset.Now - startedAt;
        if (span.TotalDays >= 1)
        {
            return $"{(int)span.TotalDays} d {span.Hours} h";
        }
        return span.TotalHours >= 1 ? $"{(int)span.TotalHours} h {span.Minutes} min" : $"{span.Minutes} min";
    }

    private static string MeterTone(double percent) => percent >= 90 ? "bad" : percent >= 75 ? "warn" : "";

    private int _devicesWithoutKey;

    private void AddBannedDevice()
    {
        if (string.IsNullOrWhiteSpace(_bannedDeviceToAdd))
        {
            return;
        }

        Input.BannedDevices.Add(_bannedDeviceToAdd);
        _bannedDeviceToAdd = string.Empty;
    }

    private void AddKnownProxy()
    {
        if (IPAddress.TryParse(_knownProxyToAdd, out _))
        {
            Input.KnownProxies.Add(_knownProxyToAdd);
        }
        else
        {
            ToastService.ShowToast2("Endereço IP inválido.", Enums.ToastType.Warning);
        }

        _knownProxyToAdd = string.Empty;
    }

    private void AddTrustedCorsOrigin()
    {
        if (string.IsNullOrWhiteSpace(_trustedCorsOriginToAdd))
        {
            return;
        }

        Input.TrustedCorsOrigins.Add(_trustedCorsOriginToAdd);
        _trustedCorsOriginToAdd = null;
    }

    private void HandleBannedDeviceKeyDown(KeyboardEventArgs args)
    {
        if (args.Key.Equals("Enter", StringComparison.OrdinalIgnoreCase))
        {
            AddBannedDevice();
        }
    }

    private void HandleKnownProxyKeyDown(KeyboardEventArgs args)
    {
        if (args.Key.Equals("Enter", StringComparison.OrdinalIgnoreCase))
        {
            AddKnownProxy();
        }
    }

    private void HandleTrustedCorsKeyDown(KeyboardEventArgs args)
    {
        if (args.Key.Equals("Enter", StringComparison.OrdinalIgnoreCase))
        {
            AddTrustedCorsOrigin();
        }
    }
    private async Task HandleValidSubmit(EditContext context)
    {
        await Save();
    }

    private void RemoveBannedDeviceItem(string item)
    {
        _bannedDeviceSelected = item;
        RemoveBannedDevice();
    }

    private void RemoveKnownProxyItem(string item)
    {
        _knownProxySelected = item;
        RemoveKnownProxy();
    }

    private void RemoveTrustedCorsOriginItem(string item)
    {
        _trustedCorsOriginSelected = item;
        RemoveTrustedCorsOrigin();
    }

    private void RemoveBannedDevice()
    {
        if (string.IsNullOrWhiteSpace(_bannedDeviceSelected))
        {
            return;
        }

        Input.BannedDevices.Remove(_bannedDeviceSelected);
        _bannedDeviceSelected = null;
    }

    private void RemoveKnownProxy()
    {
        if (string.IsNullOrWhiteSpace(_knownProxySelected))
        {
            return;
        }
        Input.KnownProxies.Remove(_knownProxySelected);
        _knownProxySelected = null;
    }

    private void RemoveTrustedCorsOrigin()
    {
        if (string.IsNullOrWhiteSpace(_trustedCorsOriginSelected))
        {
            return;
        }

        Input.TrustedCorsOrigins.Remove(_trustedCorsOriginSelected);
        _trustedCorsOriginSelected = null;
    }

    private async Task Save()
    {
        if (await TrySave())
        {
            ToastService.ShowToast("Configuração salva.");
        }
    }

    /// <summary>Salva e mostra os valores como ficaram (limites aplicados). Falha aparece na tela.</summary>
    private async Task<bool> TrySave()
    {
        try
        {
            var before = _snapshot;
            var themeBefore = string.IsNullOrEmpty(before) ? Input.Theme : System.Text.Json.JsonSerializer.Deserialize<SettingsModel>(before)?.Theme ?? Input.Theme;
            await DataService.SaveSettings(Input);
            Remotely.Server.Auth.PasswordPolicy.ApplyLockout(IdentityOptions.Value, Input);
            Input = await DataService.GetSettings();
            TakeSnapshot();
            var changed = ChangedSettings(before, _snapshot);
            if (changed.Count > 0)
            {
                // Só os nomes das opções: valores podem ter senha ou token.
                await AuditLog.Record(null, User?.UserName, Remotely.Shared.Models.AuditAreas.Server, "Alterou a configuração do servidor",
                    null, string.Join(", ", changed));
            }

            // Tema padrão novo: quem não escolheu tema próprio (como você, se for o caso) vê na hora.
            if (Input.Theme != themeBefore && User?.UserOptions?.ThemeChoice is null)
            {
                await JsInterop.ApplyTheme(Input.Theme);
            }
            return true;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Erro ao salvar a configuração do servidor.");
            ToastService.ShowToast2("Não foi possível salvar a configuração. Veja os logs do servidor.", Enums.ToastType.Error);
            return false;
        }
    }

    private async Task SaveAndTestSmtpSettings()
    {
        EnsureUserSet();

        if (!await TrySave())
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(User.Email))
        {
            ToastService.ShowToast2("O usuário não tem e-mail definido.", Enums.ToastType.Warning);
            return;
        }

        var success = await EmailSender.SendTemplateAsync(User.Email, Remotely.Server.Services.Email.EmailTemplateCatalog.Test,
            new Dictionary<string, string?> { ["nome"] = User.UserOptions?.DisplayName is { Length: > 0 } displayName ? displayName : User.UserName },
            User.OrganizationID);
        if (success)
        {
            ToastService.ShowToast($"E-mail de teste enviado para {User.Email}. Verifique a caixa de entrada (ou o spam).");
            _alertMessage = $"E-mail de teste enviado para {User.Email}. Verifique a caixa de entrada (ou o spam).";
        }
        else
        {
            ToastService.ShowToast("Erro ao enviar o e-mail. O motivo está em Servidor › Fila de e-mails.", classString: "bg-danger");
            _alertMessage = "Erro ao enviar o e-mail. O motivo está em Servidor › Fila de e-mails (a fila tenta de novo sozinha).";
        }
    }

    // Administradores do servidor: as mudanças ficam pendentes até "Salvar administradores".
    private readonly Dictionary<string, bool> _pendingServerAdmins = new();

    private bool IsServerAdminDraft(RemotelyUser user) =>
        _pendingServerAdmins.TryGetValue(user.Id, out var value) ? value : user.IsServerAdmin;

    private void ToggleServerAdmin(RemotelyUser user, ChangeEventArgs ev)
    {
        var value = ev.Value is true;
        if (value == user.IsServerAdmin)
        {
            _pendingServerAdmins.Remove(user.Id);
        }
        else
        {
            _pendingServerAdmins[user.Id] = value;
        }
    }

    private void DiscardServerAdmins() => _pendingServerAdmins.Clear();

    private async Task SaveServerAdmins()
    {
        EnsureUserSet();
        if (!User.IsServerAdmin || _pendingServerAdmins.Count == 0)
        {
            return;
        }

        foreach (var (userId, isAdmin) in _pendingServerAdmins.ToList())
        {
            var target = _userList.FirstOrDefault(x => x.Id == userId);
            if (target is null || target.Id == User.Id)
            {
                continue;
            }
            await DataService.SetIsServerAdmin(userId, isAdmin, User.Id);
            target.IsServerAdmin = isAdmin;
            await AuditLog.Record(null, User.UserName, Remotely.Shared.Models.AuditAreas.Server,
                isAdmin ? "Tornou administrador do servidor" : "Tirou de administrador do servidor", target.UserName);
        }
        _pendingServerAdmins.Clear();
        ToastService.ShowToast2("Administradores do servidor salvos.", Enums.ToastType.Success);
    }

    private void ShowOutdatedDevices()
    {
        if (OutdatedDevices.Any())
        {
            var outdatedDeviceNames = DataService
                .GetDevices(OutdatedDevices)
                .Select(x => $"{x.DeviceName}");

            var body = outdatedDeviceNames.ToArray();

            ModalService.ShowModal("Dispositivos desatualizados", body);
        }
        else
        {
            ModalService.ShowModal("Dispositivos desatualizados", new[] { "Não há dispositivos desatualizados online no momento." });
        }
    }

    private async Task UpdateAllDevices()
    {
        EnsureUserSet();

        if (!User.IsServerAdmin)
        {
            return;
        }

        if (!OutdatedDevices.Any())
        {
            ToastService.ShowToast("Nenhum agente precisa de atualização.");
            return;
        }

        var sent = await AgentUpdater.UpdateNow(OutdatedDevices);
        ToastService.ShowToast($"Atualizando {sent} agente(s). Eles ficam offline por cerca de um minuto e voltam na versão nova.");
    }
}
