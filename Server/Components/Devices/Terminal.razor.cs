using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Remotely.Server.Components.ModalContents;
using Remotely.Server.Hubs;
using Remotely.Server.Models.Messages;
using Remotely.Server.Services;
using Remotely.Server.Services.Stores;
using Remotely.Shared.Entities;
using Remotely.Shared.Enums;
using Remotely.Shared.Models;
using Remotely.Shared.Utilities;

namespace Remotely.Server.Components.Devices;

public partial class Terminal : AuthComponentBase, IDisposable
{
    private string? _inputText;

    private string? _lastCompletionInput;
    private int _lastCursorIndex;
    private ScriptingShell _shell;

    private ElementReference _terminalInput;
    private string? _terminalOpenClass;
    private ElementReference _terminalWindow;
    private List<SavedScript>? _quickScripts;

    private static readonly ScriptingShell[] Shells = [ScriptingShell.PSCore, ScriptingShell.WinPS, ScriptingShell.CMD, ScriptingShell.Bash];

    private bool IsOpen => _terminalOpenClass == "open";
    private int SelectedCount => CardStore.SelectedDevices.Count();

    private static string ShellLabel(ScriptingShell shell) => shell switch
    {
        ScriptingShell.PSCore => "PowerShell 7",
        ScriptingShell.WinPS => "Windows PowerShell",
        ScriptingShell.CMD => "CMD",
        ScriptingShell.Bash => "Bash",
        _ => shell.ToString()
    };

    private static string ShellHint(ScriptingShell shell) => shell switch
    {
        ScriptingShell.PSCore => "PowerShell 7 (pwsh): Windows, Linux e macOS. Tem autocompletar com Tab.",
        ScriptingShell.WinPS => "Windows PowerShell 5.1, que já vem no Windows. Tem autocompletar com Tab.",
        ScriptingShell.CMD => "Prompt de comando do Windows.",
        ScriptingShell.Bash => "Linux e macOS (no Windows, só com WSL).",
        _ => ""
    };

    private static string ShellPrompt(ScriptingShell shell) => shell switch
    {
        ScriptingShell.CMD => "C:\\>",
        ScriptingShell.Bash => "$",
        _ => "PS>"
    };

    private static string ShellExample(ScriptingShell shell) => shell switch
    {
        ScriptingShell.CMD => "ipconfig /all",
        ScriptingShell.Bash => "uptime",
        _ => "Get-Service Spooler"
    };

    [Inject]
    private ISelectedCardsStore CardStore { get; init; } = null!;

    [Inject]
    private ICircuitConnection CircuitConnection { get; init; } = null!;

    [Inject]
    private IDataService DataService { get; init; } = null!;

    private string InputText
    {
        get => _inputText ?? string.Empty;
        set
        {
            _inputText = value;
            if (TryMatchShellShortcuts())
            {
                _inputText = string.Empty;
            }
        }
    }

    [Inject]
    private IJsInterop JsInterop { get; init; } = null!;

    [Inject]
    private ILogger<Terminal> Logger { get; init; } = null!;

    [Inject]
    private IModalService ModalService { get; init; } = null!;

    private EventCallback<SavedScript> RunQuickScript =>
        EventCallback.Factory.Create<SavedScript>(this, async script =>
        {
            EnsureUserSet();
            if (!CardStore.SelectedDevices.Any())
            {
                ToastService.ShowToast2("Selecione pelo menos um computador na lista.", Enums.ToastType.Warning);
                return;
            }

            var scriptRun = new ScriptRun
            {
                OrganizationID = User.OrganizationID,
                RunAt = Time.Now,
                SavedScriptId = script.Id,
                RunOnNextConnect = false,
                Initiator = User.UserName,
                InputType = ScriptInputType.OneTimeScript,
                Devices = DataService.GetDevices(CardStore.SelectedDevices)
            };

            await DataService.AddScriptRun(scriptRun);

            await CircuitConnection.RunScript(CardStore.SelectedDevices, script.Id, scriptRun.Id, ScriptInputType.OneTimeScript);

            ToastService.ShowToast2($"Rodando \"{script.Name}\" em {scriptRun.Devices.Count} computador(es). A saída aparece no Terminal.", Enums.ToastType.Success);
        });

    [Inject]
    private ITerminalStore TerminalStore { get; init; } = null!;
    [Inject]
    private IToastService ToastService { get; init; } = null!;


    protected override Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            JsInterop.PreventTabOut(_terminalInput);
        }
        return base.OnAfterRenderAsync(firstRender);
    }

    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();
        await Register<PowerShellCompletionsMessage, string>(
            CircuitConnection.ConnectionId, 
            HandlePowerShellCompletionsMessage);
        TerminalStore.TerminalLinesChanged += TerminalStore_TerminalLinesChanged;
        CardStore.SelectedDevicesChanged += CardStore_SelectedDevicesChanged;
    }

    public new void Dispose()
    {
        TerminalStore.TerminalLinesChanged -= TerminalStore_TerminalLinesChanged;
        CardStore.SelectedDevicesChanged -= CardStore_SelectedDevicesChanged;
        base.Dispose();
    }

    private async void CardStore_SelectedDevicesChanged(object? sender, EventArgs e)
    {
        try
        {
            await InvokeAsync(StateHasChanged);
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "Error while refreshing terminal selection count.");
        }
    }

    private async Task LoadQuickScripts()
    {
        EnsureUserSet();
        _quickScripts = await DataService.GetQuickScripts(User.Id);
    }

    private void ClearOutput()
    {
        TerminalStore.TerminalLines.Clear();
        TerminalStore.InvokeLinesChanged();
    }

    private void RunInput()
    {
        if (string.IsNullOrWhiteSpace(InputText))
        {
            return;
        }
        var devices = CardStore.SelectedDevices.ToArray();
        if (devices.Length == 0)
        {
            ToastService.ShowToast2("Selecione pelo menos um computador na lista.", Enums.ToastType.Warning);
            return;
        }
        CircuitConnection.ExecuteCommandOnAgent(_shell, InputText, devices);
        TerminalStore.AddTerminalHistory(InputText);
        InputText = string.Empty;
    }

    private void ApplyCompletion(PwshCommandCompletion completion)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_lastCompletionInput))
            {
                return;
            }

            var match = completion.CompletionMatches[completion.CurrentMatchIndex];

            var replacementText = string.Concat(
                _lastCompletionInput[..completion.ReplacementIndex],
                match.CompletionText,
                _lastCompletionInput[(completion.ReplacementIndex + completion.ReplacementLength)..]);

            InputText = replacementText;
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Error appying command completion.");
        }
    }

    private async Task DisplayCompletions(List<PwshCompletionResult> completionMatches)
    {
        var deviceId = CardStore.SelectedDevices.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return;
        }

        var deviceResult = await DataService.GetDevice(deviceId);

        if (!deviceResult.IsSuccess)
        {
            ToastService.ShowToast2(deviceResult.Reason, Enums.ToastType.Warning);
            return;
        }

        TerminalStore.AddTerminalLine(
            $"Completions for {deviceResult.Value.DeviceName}",
            className: "font-weight-bold");

        foreach (var match in completionMatches)
        {
            TerminalStore.AddTerminalLine(match.CompletionText, className: "", title: match.ToolTip);
        }
    }

    private void EvaluateInputKeypress(KeyboardEventArgs ev)
    {
        if (ev.Key.Equals("Enter", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(InputText) || ev.ShiftKey)
            {
                return;
            }

            RunInput();
        }
    }

    private async Task EvaluateKeyDown(KeyboardEventArgs ev)
    {
        if (!ev.Key.Equals("Tab", StringComparison.OrdinalIgnoreCase) &&
            !ev.Key.Equals("Shift", StringComparison.OrdinalIgnoreCase))
        {
            _lastCompletionInput = null;
        }


        if (ev.Key.Equals("ArrowUp", StringComparison.OrdinalIgnoreCase))
        {
            InputText = TerminalStore.GetTerminalHistory(false);
        }
        else if (ev.Key.Equals("ArrowDown", StringComparison.OrdinalIgnoreCase))
        {
            InputText = TerminalStore.GetTerminalHistory(true);
        }
        else if (ev.Key.Equals("Tab", StringComparison.OrdinalIgnoreCase))
        {
            if (_shell != ScriptingShell.PSCore && _shell != ScriptingShell.WinPS)
            {
                ToastService.ShowToast("O autocompletar com Tab exige PowerShell.", classString: "bg-warning");
                return;
            }

            if (!CardStore.SelectedDevices.Any())
            {
                ToastService.ShowToast("Nenhum dispositivo selecionado.", classString: "bg-warning");
                return;
            }

            if (string.IsNullOrWhiteSpace(InputText))
            {
                return;
            }

            await GetNextCompletion(!ev.ShiftKey);
        }
        else if (ev.CtrlKey && ev.Key.Equals(" ", StringComparison.OrdinalIgnoreCase))
        {
            if (!CardStore.SelectedDevices.Any())
            {
                return;
            }

            await ShowAllCompletions();
        }
        else if (ev.CtrlKey && ev.Key.Equals("q", StringComparison.OrdinalIgnoreCase))
        {
            ClearOutput();
        }
    }

    private async Task GetNextCompletion(bool forward)
    {
        if (string.IsNullOrWhiteSpace(_lastCompletionInput))
        {
            _lastCompletionInput = InputText;
            _lastCursorIndex = await JsInterop.GetCursorIndex(_terminalInput);
        }

        await CircuitConnection.GetPowerShellCompletions(_lastCompletionInput, _lastCursorIndex, CompletionIntent.NextResult, forward);
    }

    private async Task HandlePowerShellCompletionsMessage(object subscriber, PowerShellCompletionsMessage message)
    {
        var completion = message.Completion;
        var intent = message.Intent;

        switch (intent)
        {
            case CompletionIntent.ShowAll:
                await DisplayCompletions(completion.CompletionMatches);
                break;
            case CompletionIntent.NextResult:
                ApplyCompletion(completion);
                break;
            default:
                break;
        }
        TerminalStore.InvokeLinesChanged();
    }

    private async Task ShowAllCompletions()
    {
        if (string.IsNullOrWhiteSpace(_lastCompletionInput))
        {
            _lastCompletionInput = InputText;
            _lastCursorIndex = await JsInterop.GetCursorIndex(_terminalInput);
        }

        await CircuitConnection.GetPowerShellCompletions(_lastCompletionInput, _lastCursorIndex, CompletionIntent.ShowAll, false);
    }

    private void ShowTerminalHelp()
    {
        ModalService.ShowModal("Ajuda do terminal",
        [
            "Digite comandos que serão executados em todos os dispositivos selecionados.",

            "O autocompletar está disponível para PowerShell Core (PSCore) e Windows PowerShell (WinPS). Tab e Shift + Tab " +
            "percorrem as sugestões. Ctrl + Espaço mostra todas as opções.",

            "Com mais de um dispositivo selecionado, o sistema de arquivos do primeiro é usado para " +
            "completar caminhos de arquivos e pastas.",

            "O PowerShell Core é multiplataforma e funciona em todos os sistemas. O Bash funciona " +
            "no Windows se o WSL (Subsistema do Windows para Linux) estiver instalado.",

            "As setas para cima e para baixo navegam pelo histórico. Ctrl + Q limpa a saída.",

            "Observação: o primeiro comando ou autocompletar no PS Core leva alguns segundos enquanto o serviço " +
            "inicia no dispositivo remoto."
        ]);
    }

    private async void TerminalStore_TerminalLinesChanged(object? sender, EventArgs e)
    {
        // async void event handler: an unhandled exception here would tear down
        // the whole process, so it must be caught (e.g. circuit already disposed).
        try
        {
            await InvokeAsync(StateHasChanged);
            JsInterop.ScrollToEnd(_terminalWindow);
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Error while refreshing terminal output.");
        }
    }
    private void ToggleTerminalOpen()
    {
        if (string.IsNullOrWhiteSpace(_terminalOpenClass))
        {
            _terminalOpenClass = "open";
        }
        else
        {
            _terminalOpenClass = string.Empty;
        }
    }
    private bool TryMatchShellShortcuts()
    {
        EnsureUserSet();

        var currentText = InputText?.Trim()?.ToLower();

        if (string.IsNullOrWhiteSpace(currentText))
        {
            return false;
        }

        if (User.UserOptions is null)
        {
            return false;
        }

        if (currentText.Equals(User.UserOptions.CommandModeShortcutPSCore.ToLower()))
        {
            _shell = ScriptingShell.PSCore;
            return true;
        }
        else if (currentText.Equals(User.UserOptions.CommandModeShortcutCMD.ToLower()))
        {
            _shell = ScriptingShell.CMD;
            return true;
        }
        else if (currentText.Equals(User.UserOptions.CommandModeShortcutWinPS.ToLower()))
        {
            _shell = ScriptingShell.WinPS;
            return true;
        }
        else if (currentText.Equals(User.UserOptions.CommandModeShortcutBash.ToLower()))
        {
            _shell = ScriptingShell.Bash;
            return true;
        }
        return false;
    }
}
