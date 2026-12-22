import * as Utilities from "./Utilities.js";
import * as UI from "./UI.js";
import { RemoteControlMode } from "./Enums/RemoteControlMode.js";
import { ClipboardWatcher } from "./ClipboardWatcher.js";
import { DtoMessageHandler } from "./DtoMessageHandler.js";
import { MessageSender } from "./MessageSender.js";
import { SessionRecorder } from "./SessionRecorder.js";
import { ApplyInputHandlers } from "./InputEventHandlers.js";
import { ViewerHubConnection } from "./ViewerHubConnection.js";
import { GetSettings, SetSettings } from "./SettingsService.js";
import { RemoteControlViewerOptions } from "./Interfaces/Dtos.js";
import { ViewerQuery } from "./Contracts.js";

var queryString = Utilities.ParseSearchString();

export const ViewerApp = {
    ClipboardWatcher: new ClipboardWatcher(),
    MessageSender: new MessageSender(),
    ViewerHubConnection: new ViewerHubConnection(),
    DtoMessageHandler: new DtoMessageHandler(),
    SessionRecorder: new SessionRecorder(),
    SessionId: queryString[ViewerQuery.SessionId] ? decodeURIComponent(queryString[ViewerQuery.SessionId]) : "",
    AccessKey: queryString[ViewerQuery.AccessKey] ? decodeURIComponent(queryString[ViewerQuery.AccessKey]) : "",
    RequesterName: queryString[ViewerQuery.RequesterName] ? decodeURIComponent(queryString[ViewerQuery.RequesterName]) : "",
    ViewOnlyMode: queryString[ViewerQuery.ViewOnly] ?
        decodeURIComponent(queryString[ViewerQuery.ViewOnly]).toLowerCase() == "true" :
        false,
    Mode: RemoteControlMode.Unknown,
    /** Computador desta sessão (para o painel lateral). Vem das opções do servidor. */
    // Do endereço aberto pelo painel: permite "Reconectar" mesmo depois de recarregar a página.
    DeviceId: queryString[ViewerQuery.DeviceId] ? decodeURIComponent(queryString[ViewerQuery.DeviceId]) : "",
    /** Reiniciado pelo técnico: a página espera o computador voltar. */
    IsWaitingForRestart: false,
    IsWaitingForElevation: false,
    /** O técnico clicou em Encerrar: a aba fecha sozinha. */
    EndedByTechnician: false,
    /** Pasta escolhida em "Enviar arquivo" para o próximo envio. */
    PendingUploadDestination: null as string | null,
    /** Opções da sessão vindas do servidor (permissões, tela preta, anotação, GLPI). */
    Options: null as RemoteControlViewerOptions | null,
    /** Tela preta ligada no computador (estado confirmado por ele). */
    PrivacyScreenOn: false,
    /** "Liga sozinha ao conectar" já pedida nesta conexão com o computador. */
    PrivacyAutoRequested: false,
    /** A primeira tela do computador já chegou. */
    ScreenReady: false,
    Settings: GetSettings(),

    Init: () => {
        ViewerApp.Mode = queryString[ViewerQuery.Mode] ?
            RemoteControlMode[decodeURIComponent(queryString[ViewerQuery.Mode])] ?? RemoteControlMode.Unknown :
            RemoteControlMode.Attended;

        if (ViewerApp.ViewOnlyMode) {
            UI.ViewOnlyButton.classList.add("toggled");
        }

        ApplyInputHandlers();

        // Fechar a aba/navegador sem o X também encerra a sessão no computador do usuário.
        window.addEventListener("pagehide", () => ViewerApp.ViewerHubConnection.NotifyClosing());

        if (UI.RequesterNameInput.value) {
            ViewerApp.RequesterName = UI.RequesterNameInput.value;
        }
        else if (ViewerApp.Settings.DisplayName) {
            UI.RequesterNameInput.value = ViewerApp.Settings.DisplayName;
            ViewerApp.RequesterName = ViewerApp.Settings.DisplayName;
        }

        if (ViewerApp.Mode == RemoteControlMode.Unattended) {
            // Ctrl+Alt+Del only works when screen caster is launched from
            // a service (i.e. unattended mode).
            UI.CtrlAltDelButton.classList.remove("d-none");
            UI.WindowsSessionMenuButton.classList.remove("d-none");
            ViewerApp.ViewerHubConnection.Connect();
            UI.StatusMessage.innerHTML = "Conectando ao dispositivo remoto";
        }
        else {
            UI.SessionIDInput.value = ViewerApp.SessionId;
            UI.RequesterNameInput.value = ViewerApp.RequesterName;
            UI.ToggleConnectUI(true);
        }
    },
    ConnectToClient: () => {
        ViewerApp.SessionId = UI.SessionIDInput.value.split(" ").join("").trim();

        if (!ViewerApp.SessionId) {
            UI.ShowToast("Informe o ID da sessão");
            UI.SetStatusMessage("Informe o ID da sessão.");
            return;
        }

        UI.ConnectButton.disabled = true;
        UI.ConnectButton.innerText = "Solicitando controle remoto";
        ViewerApp.RequesterName = UI.RequesterNameInput.value;
        ViewerApp.Mode = RemoteControlMode.Attended;
        ViewerApp.ViewerHubConnection.Connect();

        ViewerApp.Settings.DisplayName = ViewerApp.RequesterName;
        SetSettings(ViewerApp.Settings);
    }
}

window["ViewerApp"] = ViewerApp;
