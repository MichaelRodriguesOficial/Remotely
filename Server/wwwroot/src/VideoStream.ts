import { ViewerApp } from "./App.js";
import { Screen2DContext, ScreenViewer, ShowToast, VideoCodecButton } from "./UI.js";
import { GetSettings, SetSettings } from "./SettingsService.js";
import { VideoCodecDto } from "./Interfaces/Dtos.js";

// Vídeo H.264 no acesso remoto (experimental). O computador manda H.264 Annex B
// (SPS/PPS no próprio fluxo), então o decodificador dispensa "description".
const CodecString = "avc1.42E033";

let decoder: VideoDecoder | null = null;
let active = false;
let waitingKeyFrame = true;
let lastKeyRequest = 0;
let encoderName: string | null = null;

function BrowserHasDecoder(): boolean {
    return typeof (window as any).VideoDecoder === "function";
}

async function IsSupported(): Promise<boolean> {
    if (!BrowserHasDecoder()) {
        return false;
    }
    try {
        const result = await VideoDecoder.isConfigSupported({ codec: CodecString, optimizeForLatency: true });
        return result.supported === true;
    }
    catch {
        return false;
    }
}

function CloseDecoder() {
    if (decoder && decoder.state != "closed") {
        try {
            decoder.close();
        }
        catch { }
    }
    decoder = null;
}

function EnsureDecoder() {
    if (decoder && decoder.state != "closed") {
        return;
    }
    decoder = new VideoDecoder({
        output: frame => {
            try {
                Screen2DContext.drawImage(frame, 0, 0, ScreenViewer.width, ScreenViewer.height);
            }
            finally {
                frame.close();
            }
        },
        error: err => {
            console.error("H.264 decode error.", err);
            FallBack("O navegador não conseguiu mostrar o vídeo H.264. Voltando para JPEG.");
        }
    });
    decoder.configure({ codec: CodecString, optimizeForLatency: true });
    waitingKeyFrame = true;
}

function RequestKeyFrame() {
    const now = Date.now();
    if (now - lastKeyRequest < 1000) {
        return;
    }
    lastKeyRequest = now;
    ViewerApp.MessageSender.SendVideoCodec("h264", true);
}

async function FallBack(message: string | null) {
    CloseDecoder();
    active = false;
    await ViewerApp.MessageSender.SendVideoCodec("jpeg", false);
    if (message) {
        ShowToast(message, 8000);
    }
    UpdateButton();
}

export function UpdateButton() {
    if (!VideoCodecButton) {
        return;
    }
    const on = GetSettings().VideoH264 === true;
    VideoCodecButton.classList.toggle("toggled", on);
    VideoCodecButton.title = on
        ? (active ? `Usando ${encoderName ?? "H.264"}. Clique para voltar ao JPEG.` : "Pedido ao computador...")
        : "Experimental. Vídeo H.264 com a placa de vídeo do computador (Windows): menos banda e imagem mais fluida. Precisa de Chrome ou Edge.";
}

/** A tela do computador chegou: se o técnico deixou ligado, pede H.264. */
export async function OnScreenReady() {
    UpdateButton();
    if (GetSettings().VideoH264 === true && await IsSupported()) {
        EnsureDecoder();
        await ViewerApp.MessageSender.SendVideoCodec("h264", true);
    }
}

export async function Toggle() {
    const settings = GetSettings();
    const turnOn = settings.VideoH264 !== true;
    if (turnOn && !await IsSupported()) {
        ShowToast("Este navegador não mostra vídeo H.264 (WebCodecs). Use Chrome ou Edge atualizados.", 7000);
        return;
    }
    settings.VideoH264 = turnOn;
    SetSettings(settings);
    ViewerApp.Settings = settings;
    if (turnOn) {
        EnsureDecoder();
        await ViewerApp.MessageSender.SendVideoCodec("h264", true);
        ShowToast("Pedindo vídeo H.264 ao computador (experimental)...");
    }
    else {
        await FallBack(null);
        ShowToast("Voltando para JPEG.");
    }
    UpdateButton();
}

/** Resposta do computador: o formato em uso. */
export function HandleState(state: VideoCodecDto) {
    if (state.Codec == "h264") {
        active = true;
        encoderName = state.Encoder;
        EnsureDecoder();
        ShowToast(`Vídeo H.264 ligado: ${state.Encoder ?? "codificador do Windows"} (experimental).`);
    }
    else {
        const wasActive = active;
        active = false;
        CloseDecoder();
        if (state.Message) {
            ShowToast(state.Message, 8000);
        }
        else if (wasActive) {
            ShowToast("Imagem em JPEG.");
        }
    }
    UpdateButton();
}

/** Quadro H.264 recebido no fluxo da tela. */
export function Decode(data: ArrayBuffer, isKeyFrame: boolean, timestampMs: number) {
    if (!BrowserHasDecoder()) {
        FallBack("Este navegador não mostra vídeo H.264. Voltando para JPEG.");
        return;
    }
    EnsureDecoder();
    if (waitingKeyFrame && !isKeyFrame) {
        RequestKeyFrame();
        return;
    }
    waitingKeyFrame = false;
    try {
        decoder.decode(new EncodedVideoChunk({
            type: isKeyFrame ? "key" : "delta",
            timestamp: timestampMs * 1000,
            data: data
        }));
    }
    catch (ex) {
        console.error("H.264 decode failed.", ex);
        waitingKeyFrame = true;
        RequestKeyFrame();
    }
}
