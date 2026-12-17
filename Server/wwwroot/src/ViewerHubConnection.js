import * as UI from "./UI.js";
import { ViewerApp } from "./App.js";
import { RemoteControlMode } from "./Enums/RemoteControlMode.js";
import { ShowToast } from "./UI.js";
import { ChunkDto } from "./DtoChunker.js";
import { ProcessStream } from "./CaptureProcessor.js";
import { HubConnectionState } from "./Enums/HubConnectionState.js";
import { StreamingState } from "./Models/StreamingState.js";
import { RequestAutoPrivacy } from "./DtoMessageHandler.js";
import { QueueWelcome, SetRemoteUser } from "./ChatPanel.js";
import { PrivacyScreenModes, UnattendedViewerQuery } from "./Contracts.js";
import * as DirectConnection from "./DirectConnection.js";
const MsgPack = window["MessagePack"];
var signalR = window["signalR"];
export class ViewerHubConnection {
    constructor() {
        this.PartialCaptureFrames = [];
        this.CloseToken = "";
        this._closingSent = false;
        /** Esconde o que o perfil do técnico não permite. O servidor também bloqueia. */
        /** Botões escondidos pelas permissões (para mostrar de novo ao assumir o controle). */
        this.HiddenByPermissions = [];
        /**
         * Cada pedido de imagem é uma "geração". Numa troca de usuário o Windows avisa várias vezes e o app é
         * reaberto em seguida mais de uma vez; o fluxo antigo que acabava (ou "Tempo esgotado") desmontava a
         * tela do fluxo novo, e o técnico ficava fora com a sessão ainda aberta no computador.
         */
        this._streamGeneration = 0;
        this._streamSubscription = null;
        this._streamingState = null;
    }
    Connect() {
        if (this.Connection) {
            this.Connection.stop();
        }
        DirectConnection.Stop();
        this.Connection = new signalR.HubConnectionBuilder()
            .withUrl("/hubs/viewer")
            .withHubProtocol(new signalR.protocols.msgpack.MessagePackHubProtocol())
            .withKeepAliveInterval(5000)
            .configureLogging(signalR.LogLevel.Information)
            .build();
        this.CloseToken = "";
        this._closingSent = false;
        this.ApplyMessageHandlers(this.Connection);
        this.Connection.start().then(async () => {
            try {
                this.CloseToken = await this.Connection.invoke("GetCloseToken");
            }
            catch (e) {
                console.warn("Could not get close token.", e);
            }
            this.SendScreenCastRequestToDevice();
        }).catch(err => {
            console.error(err.toString());
            console.log("Conexão encerrada.");
            UI.StatusMessage.textContent = `Erro de conexão: ${err.message}`;
            UI.ToggleConnectUI(true);
        });
        this.Connection.onclose(() => {
            ViewerApp.IsWaitingForRestart = false;
            UI.HideWaitOverlay();
            ViewerApp.ClipboardWatcher.Stop();
            if (!UI.StatusMessage.innerText) {
                UI.SetStatusMessage("Conexão encerrada.");
            }
            UI.ToggleConnectUI(true);
            // No acesso aberto pelo painel, a aba fecha quando o técnico encerra; nos outros casos
            // aparece o motivo (recusado, encerrado no computador, sessão parada...).
            if (ViewerApp.Mode == RemoteControlMode.Unattended) {
                UI.ShowSessionEnded(UI.StatusMessage.innerText, ViewerApp.EndedByTechnician);
            }
        });
    }
    /**
     * Chamado quando a aba ou o navegador fecha sem clicar no X: avisa o servidor
     * pelo hub e por sendBeacon, para a sessão terminar na hora no computador do usuário.
     */
    NotifyClosing() {
        var _a;
        if (this._closingSent) {
            return;
        }
        this._closingSent = true;
        try {
            if (((_a = this.Connection) === null || _a === void 0 ? void 0 : _a.state) == HubConnectionState.Connected) {
                this.Connection.send("ViewerClosing");
            }
        }
        catch (_b) { }
        try {
            if (this.CloseToken && navigator.sendBeacon) {
                navigator.sendBeacon("/api/viewer/closed", new Blob([this.CloseToken], { type: "text/plain" }));
            }
        }
        catch (_c) { }
    }
    ApplyPermissions(options) {
        var _a, _b;
        // Desfaz o que a aplicação anterior escondeu: as permissões podem ter mudado (ex.: assumiu o controle).
        for (const element of this.HiddenByPermissions) {
            element.classList.remove("d-none");
            element.removeAttribute("disabled");
        }
        this.HiddenByPermissions = [];
        const hide = (element, condition) => {
            if (element && condition) {
                if (!element.classList.contains("d-none")) {
                    this.HiddenByPermissions.push(element);
                }
                element.classList.add("d-none");
                element.setAttribute("disabled", "disabled");
            }
        };
        const noInput = options.AllowInput === false;
        const noSystem = options.AllowSystemActions === false || noInput;
        ViewerApp.Options = options;
        ViewerApp.DeviceId = options.DeviceId || "";
        this.ShowRemoteUser(options);
        if (UI.PanelButton) {
            UI.PanelButton.classList.toggle("d-none", !ViewerApp.DeviceId);
        }
        if (UI.SidePanelPopout && ViewerApp.DeviceId) {
            UI.SidePanelPopout.href = `/device-details/${encodeURIComponent(ViewerApp.DeviceId)}`;
        }
        // Copiar e colar automático só começa com a sessão aceita e se o perfil permitir.
        if (options.AllowClipboard !== false && !noInput) {
            ViewerApp.ClipboardWatcher.WatchClipboard();
        }
        hide(UI.ClipboardSyncButton, options.AllowClipboard === false || noInput);
        hide(UI.TypeClipboardButton, noInput);
        hide(UI.ShortcutsButton, noInput);
        hide(UI.RestartButton, noSystem || ViewerApp.Mode != RemoteControlMode.Unattended);
        hide(UI.RestartSafeButton, noSystem || ViewerApp.Mode != RemoteControlMode.Unattended ||
            !(options.DevicePlatform || "").toLowerCase().includes("windows"));
        if (noInput) {
            ViewerApp.ViewOnlyMode = true;
            UI.ViewOnlyButton.classList.add("toggled");
        }
        (_a = UI.TakeControlButton) === null || _a === void 0 ? void 0 : _a.classList.toggle("d-none", options.CanTakeControl !== true);
        (_b = UI.ElevateButton) === null || _b === void 0 ? void 0 : _b.classList.toggle("d-none", options.CanElevate !== true || ViewerApp.Mode != RemoteControlMode.Attended);
        hide(UI.ViewOnlyButton, noInput);
        hide(UI.KeyboardButton, noInput);
        hide(UI.FileTransferButton, options.AllowFiles === false);
        hide(UI.ClipboardTransferButton, options.AllowClipboard === false || noInput);
        hide(UI.BlockInputButton, noSystem);
        const platform = (options.DevicePlatform || "").toLowerCase();
        hide(UI.PrivacyScreenButton, noSystem || options.PrivacyScreen == PrivacyScreenModes.Deny ||
            (platform.length > 0 && !platform.includes("windows")));
        RequestAutoPrivacy();
        hide(UI.CtrlAltDelButton, noSystem);
        hide(UI.WindowsSessionMenuButton, noSystem);
        if (noInput && options.CanTakeControl === true) {
            ShowToast("Somente visualizar. Para usar o mouse e o teclado, clique em \"Assumir controle\".", 7000);
        }
        else if (noInput) {
            ShowToast("Sessão só de visualização (perfil de acesso).");
        }
        else if (options.AllowFiles === false || options.AllowClipboard === false || options.AllowSystemActions === false) {
            ShowToast("Seu perfil de acesso limita algumas ações nesta sessão.");
        }
    }
    /** Quem está logado no computador: na barra (ao lado do tempo de sessão) e no chat. */
    ShowRemoteUser(options) {
        const name = (options.RemoteUserName || "").trim();
        const login = (options.RemoteUserLogin || "").trim();
        const label = document.getElementById("remoteUserLabel");
        const text = document.getElementById("remoteUserText");
        if (label && text) {
            text.textContent = name || login;
            label.classList.toggle("d-none", !(name || login));
            label.title = name && login && name != login
                ? `Usuário logado: ${name} (${login})`
                : `Usuário logado: ${name || login}`;
        }
        const identity = document.getElementById("rcIdentity");
        if (identity) {
            identity.title = name || login
                ? `${options.DeviceName || "Computador"} · usuário logado: ${name || login}${login && name && login != name ? ` (${login})` : ""}`
                : "Computador conectado e tempo de sessão";
        }
        SetRemoteUser(name, login, options.DeviceName);
    }
    /** Anotação da sessão no histórico (e no GLPI, se pedido). */
    async SaveSessionNote(note, glpiMode, ticketId) {
        var _a;
        if (((_a = this.Connection) === null || _a === void 0 ? void 0 : _a.state) != HubConnectionState.Connected) {
            return { IsSuccess: false, Reason: "Sem conexão com o servidor." };
        }
        try {
            return await this.Connection.invoke("SaveSessionNote", note, glpiMode, ticketId);
        }
        catch (e) {
            console.error(e);
            return { IsSuccess: false, Reason: "Não foi possível salvar a anotação." };
        }
    }
    /** Reinicia o computador; a sessão continua e reconecta quando ele voltar. */
    async RestartDevice(mode) {
        var _a;
        if (((_a = this.Connection) === null || _a === void 0 ? void 0 : _a.state) != HubConnectionState.Connected) {
            return { IsSuccess: false, Reason: "Sem conexão com o servidor." };
        }
        try {
            return await this.Connection.invoke("RestartDevice", mode);
        }
        catch (e) {
            console.error(e);
            return { IsSuccess: false, Reason: "Não foi possível reiniciar o computador." };
        }
    }
    async ChangeWindowsSession(sessionID) {
        if (ViewerApp.Mode == RemoteControlMode.Unattended) {
            await this.Connection.invoke("ChangeWindowsSession", sessionID);
        }
    }
    /**
     * Sessão assistida: pede ao agente para reabrir a sessão como administrador (SYSTEM). O visualizador
     * reconecta sozinho quando o app do agente estiver pronto (RelaunchedScreenCasterReady).
     */
    async ElevateSession() {
        var _a;
        if (((_a = this.Connection) === null || _a === void 0 ? void 0 : _a.state) != HubConnectionState.Connected) {
            return { IsSuccess: false, Reason: "Sem conexão com o servidor." };
        }
        try {
            return await this.Connection.invoke("ElevateAttendedSession");
        }
        catch (e) {
            console.error(e);
            return { IsSuccess: false, Reason: "Não foi possível pedir permissão de administrador." };
        }
    }
    /** Em "Somente visualizar": passa a controlar o computador, sem reconectar. */
    async TakeControl() {
        try {
            const result = await this.Connection.invoke("RequestControl");
            if (!result.IsSuccess) {
                ShowToast(result.Reason, 7000);
                return;
            }
            const options = await this.GetRemoteControlViewerOptions();
            if (!options) {
                return;
            }
            ViewerApp.ViewOnlyMode = false;
            UI.ViewOnlyButton.classList.remove("toggled");
            this.ApplyPermissions(options);
            ShowToast("Controle assumido: o mouse e o teclado agora vão para o computador.");
        }
        catch (ex) {
            console.error(ex);
            ShowToast("Não foi possível assumir o controle.");
        }
    }
    async GetRemoteControlViewerOptions() {
        try {
            return await this.Connection.invoke("GetViewerOptions");
        }
        catch (e) {
            console.error("Error while getting viewer options from server.", e);
            return null;
        }
    }
    async InvokeCtrlAltDel() {
        var _a;
        if (((_a = this.Connection) === null || _a === void 0 ? void 0 : _a.state) != HubConnectionState.Connected) {
            return;
        }
        await this.Connection.invoke("InvokeCtrlAltDel");
    }
    async SendDtoToClient(dto, type) {
        var _a;
        if (((_a = this.Connection) === null || _a === void 0 ? void 0 : _a.state) != HubConnectionState.Connected) {
            return;
        }
        let chunks = ChunkDto(dto, type);
        for (var i = 0; i < chunks.length; i++) {
            const chunk = MsgPack.encode(chunks[i]);
            await this.Connection.invoke("SendDtoToClient", chunk);
        }
    }
    /**
     * Teclado e mouse: manda sem esperar a volta do servidor. A conexão mantém a ordem das mensagens,
     * então não precisa esperar uma tecla chegar para mandar a próxima. Com invoke, cada tecla esperava
     * a ida e volta inteira (com ~150 ms de rede, umas 3 teclas por segundo).
     */
    async SendInputToClient(dto, type) {
        var _a;
        if (((_a = this.Connection) === null || _a === void 0 ? void 0 : _a.state) != HubConnectionState.Connected) {
            return;
        }
        const chunks = ChunkDto(dto, type);
        for (let i = 0; i < chunks.length; i++) {
            await this.Connection.send("SendDtoToClient", MsgPack.encode(chunks[i]));
        }
    }
    // Subject is an interface that comes from the SignalR library.
    // But we can't use the TypeScript library like we would in
    // React/Vue, so we have to use "any" here.  This won't be an
    // issue when we rewrite the front-end.
    async SendRecordingChunks(subject) {
        await this.Connection.send("StoreSessionRecording", subject);
    }
    async SendScreenCastRequestToDevice() {
        var _a;
        const generation = ++this._streamGeneration;
        const viewerOptions = await this.GetRemoteControlViewerOptions();
        const result = await this.Connection.invoke("SendScreenCastRequestToDevice", ViewerApp.SessionId, ViewerApp.AccessKey, ViewerApp.RequesterName);
        if (!result.IsSuccess) {
            ViewerApp.IsWaitingForRestart = false;
            UI.HideWaitOverlay();
            // Recusado ou sem resposta: guarda o computador para o "Reconectar".
            try {
                const options = await this.Connection.invoke("GetViewerOptions");
                ViewerApp.DeviceId = (options === null || options === void 0 ? void 0 : options.DeviceId) || ViewerApp.DeviceId;
            }
            catch (_b) { }
            this.Connection.stop();
            UI.SetStatusMessage(result.Reason);
            return;
        }
        // As permissões do perfil só valem depois que a sessão é aceita.
        // Gravação também: o grupo do computador só é conhecido depois que a sessão é ligada a ele.
        const sessionOptions = await this.GetRemoteControlViewerOptions();
        if (sessionOptions) {
            this.ApplyPermissions(sessionOptions);
            QueueWelcome(sessionOptions.WelcomeMessage);
        }
        if (generation != this._streamGeneration) {
            // Chegou um pedido mais novo enquanto este esperava: ele cuida da imagem.
            return;
        }
        // Fluxo anterior (de uma cópia do app que já foi fechada): para de ouvir sem desmontar a tela.
        if (this._streamingState) {
            this._streamingState.StreamEnded = true;
        }
        try {
            (_a = this._streamSubscription) === null || _a === void 0 ? void 0 : _a.dispose();
        }
        catch (_c) { }
        this._streamSubscription = null;
        const streamingState = new StreamingState();
        this._streamingState = streamingState;
        ProcessStream(streamingState);
        if ((sessionOptions === null || sessionOptions === void 0 ? void 0 : sessionOptions.ShouldRecordSession) || (viewerOptions === null || viewerOptions === void 0 ? void 0 : viewerOptions.ShouldRecordSession)) {
            ViewerApp.SessionRecorder.Start();
        }
        this._streamSubscription = this.Connection.stream("GetDesktopStream")
            .subscribe({
            next: (chunk) => {
                streamingState.ReceivedChunks.push(chunk);
            },
            complete: () => {
                streamingState.StreamEnded = true;
                if (generation != this._streamGeneration) {
                    return;
                }
                DirectConnection.Stop();
                ViewerApp.SessionRecorder.Stop();
                if (ViewerApp.IsWaitingForRestart) {
                    return;
                }
                if (!UI.StatusMessage.innerText) {
                    UI.SetStatusMessage("Transmissão encerrada.");
                }
                UI.ToggleConnectUI(true);
            },
            error: (err) => {
                console.warn(err);
                streamingState.StreamEnded = true;
                if (generation != this._streamGeneration) {
                    return;
                }
                DirectConnection.Stop();
                ViewerApp.SessionRecorder.Stop();
                if (ViewerApp.IsWaitingForRestart) {
                    return;
                }
                if (!UI.StatusMessage.innerText) {
                    UI.SetStatusMessage("Transmissão encerrada.");
                }
                UI.ToggleConnectUI(true);
            },
        });
        // Conexão direta (beta): tenta abrir depois que a imagem começou a chegar pelo servidor.
        setTimeout(() => {
            if (!streamingState.StreamEnded) {
                DirectConnection.Start();
            }
        }, 1500);
    }
    ApplyMessageHandlers(hubConnection) {
        hubConnection.on("ReceiveRtcSignal", (kind, payload) => {
            DirectConnection.HandleSignal(kind, payload);
        });
        hubConnection.on("SendDtoToViewer", async (dto) => {
            await ViewerApp.DtoMessageHandler.ParseBinaryMessage(dto);
        });
        hubConnection.on("ConnectionFailed", () => {
            if (ViewerApp.IsWaitingForElevation) {
                // A elevação falhou: a sessão assistida continua como estava.
                ViewerApp.IsWaitingForElevation = false;
                UI.HideWaitOverlay();
                ShowToast("O agente não conseguiu abrir a sessão como administrador. A sessão continua como estava.", 8000);
                return;
            }
            UI.ConnectButton.removeAttribute("disabled");
            UI.ConnectButton.innerText = "Conectar";
            UI.SetStatusMessage("A conexão falhou ou foi negada.");
            ShowToast("A conexão falhou. Conecte novamente.");
            this.Connection.stop();
        });
        hubConnection.on("ReconnectFailed", () => {
            UI.ConnectButton.removeAttribute("disabled");
            UI.ConnectButton.innerText = "Conectar";
            UI.SetStatusMessage("Não foi possível reconectar.");
            ShowToast("Não foi possível reconectar.");
            this.Connection.stop();
        });
        hubConnection.on("ConnectionRequestDenied", () => {
            UI.ConnectButton.innerText = "Conectar";
            this.Connection.stop();
            UI.SetStatusMessage("Pedido de conexão negado.");
            ShowToast("Pedido de conexão negado.");
        });
        hubConnection.on("ViewerRemoved", () => {
            UI.ConnectButton.removeAttribute("disabled");
            UI.ConnectButton.innerText = "Conectar";
            UI.SetStatusMessage("A sessão foi encerrada pelo outro lado.");
            ShowToast("Sessão encerrada");
            this.Connection.stop();
        });
        hubConnection.on("ScreenCasterDisconnected", () => {
            UI.SetStatusMessage("O computador remoto desconectou.");
            this.Connection.stop();
        });
        hubConnection.on("RelaunchedScreenCasterReady", (newSessionId, newAccessKey) => {
            const newUrl = `${location.origin}${location.pathname}` +
                UnattendedViewerQuery(newSessionId, newAccessKey, ViewerApp.ViewOnlyMode);
            window.history.replaceState(null, "", newUrl);
            if (ViewerApp.IsWaitingForRestart) {
                UI.ShowWaitOverlay("Computador de volta", "Reconectando a imagem...");
                ViewerApp.IsWaitingForRestart = false;
            }
            if (ViewerApp.IsWaitingForElevation) {
                ViewerApp.IsWaitingForElevation = false;
                UI.HideWaitOverlay();
                ShowToast("Sessão com permissão de administrador. Os pedidos do Windows (UAC) agora aparecem aqui.", 8000);
            }
            // Daqui em diante é uma sessão do agente (mesmo depois de elevar uma assistida).
            ViewerApp.Mode = RemoteControlMode.Unattended;
            ViewerApp.SessionId = newSessionId;
            ViewerApp.AccessKey = newAccessKey;
            this.SendScreenCastRequestToDevice();
        });
        hubConnection.on("Reconnecting", () => {
            if (ViewerApp.IsWaitingForRestart) {
                return;
            }
            UI.SetStatusMessage("Reconectando");
            ShowToast("Reconectando");
        });
        hubConnection.on("ConsentRequested", (autoAcceptSeconds) => {
            UI.StartConsentCountdown(autoAcceptSeconds);
        });
        hubConnection.on("ShowMessage", (message) => {
            UI.StopConsentCountdown();
            if (ViewerApp.IsWaitingForRestart) {
                UI.ShowWaitOverlay("Reiniciando o computador", message);
                return;
            }
            ShowToast(message);
            UI.SetStatusMessage(message);
        });
        hubConnection.on("PingViewer", () => "Pong");
    }
}
//# sourceMappingURL=ViewerHubConnection.js.map