import { ViewerApp } from "./App.js";
import { Screen2DContext, ScreenViewer, ShowToast, VideoCodecButton } from "./UI.js";
import { GetSettings, SetSettings } from "./SettingsService.js";
import { VideoCodecDto } from "./Interfaces/Dtos.js";

// Vídeo no acesso remoto: H.265 (HEVC) quando o computador e o navegador têm, senão H.264.
// O computador manda Annex B (VPS/SPS/PPS no próprio fluxo), então o decodificador dispensa "description".
const H264CodecString = "avc1.42E033";
const HevcCodecString = "hev1.1.6.L153.B0";

let decoder: VideoDecoder | null = null;
/** Formato que o computador está mandando ("h264" ou "hevc"). */
let currentCodec = "h264";
let hevcSupport: Promise<boolean> | null = null;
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
        const result = await VideoDecoder.isConfigSupported({ codec: H264CodecString, optimizeForLatency: true });
        return result.supported === true;
    }
    catch {
        return false;
    }
}

/** O navegador decodifica H.265? (Chrome/Edge com placa de vídeo que decodifica HEVC.) */
function SupportsHevc(): Promise<boolean> {
    if (!hevcSupport) {
        hevcSupport = (async () => {
            if (!BrowserHasDecoder()) {
                return false;
            }
            try {
                const result = await VideoDecoder.isConfigSupported({
                    codec: HevcCodecString,
                    optimizeForLatency: true,
                    hardwareAcceleration: "prefer-hardware"
                } as any);
                return result.supported === true;
            }
            catch {
                return false;
            }
        })();
    }
    return hevcSupport;
}

/** O que pedir ao computador: H.265 se o navegador mostra, senão H.264. */
async function PreferredCodec(): Promise<string> {
    return await SupportsHevc() ? "hevc" : "h264";
}

function CodecLabel(codec: string): string {
    return codec == "hevc" ? "H.265" : "H.264";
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
            console.error(`${CodecLabel(currentCodec)} decode error.`, err);
            if (currentCodec == "hevc") {
                // H.265 não deu neste navegador: pede H.264 e não tenta H.265 de novo nesta página.
                hevcSupport = Promise.resolve(false);
                CloseDecoder();
                ViewerApp.MessageSender.SendVideoCodec("h264", true);
                return;
            }
            FallBack(null);
        }
    });
    decoder.configure({ codec: currentCodec == "hevc" ? HevcCodecString : H264CodecString, optimizeForLatency: true });
    waitingKeyFrame = true;
}

/**
 * O caminho da imagem mudou (conexão direta abriu ou caiu) ou um quadro chegou fora de ordem e foi
 * descartado: os quadros seguintes dependem dele. Espera o próximo quadro-chave e pede um, senão a
 * imagem fica borrada ou com blocos cinza até o próximo quadro-chave.
 */
export function WaitForKeyFrame() {
    if (!active) {
        return;
    }
    waitingKeyFrame = true;
    RequestKeyFrame();
}

function RequestKeyFrame() {
    const now = Date.now();
    if (now - lastKeyRequest < 1000) {
        return;
    }
    lastKeyRequest = now;
    ViewerApp.MessageSender.SendVideoCodec(currentCodec, true);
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
    const on = true;
    VideoCodecButton.classList.toggle("toggled", on);
    VideoCodecButton.title = on
        ? "Vídeo ligado: imagem fluida com a placa de vídeo do computador. Clique para desligar."
        : "Vídeo com a placa de vídeo do computador (Windows): menos banda e imagem mais fluida, até 60 quadros por segundo. Precisa de Chrome ou Edge.";
    // O formato em uso (H.265 ou H.264) fica só no console, para diagnóstico.
    if (active) {
        console.debug(`Video: ${CodecLabel(currentCodec)} (${encoderName ?? "?"})`);
    }
}

/** A tela do computador chegou: se o técnico deixou ligado, pede H.264. */
export async function OnScreenReady() {
    UpdateButton();
    // Vídeo sempre ligado e sem botão: H.265, H.264 ou JPEG, conforme o computador e o navegador.
    if (await IsSupported()) {
        await ViewerApp.MessageSender.SendVideoCodec(await PreferredCodec(), true);
    }
}

export async function Toggle() {
    const settings = GetSettings();
    const turnOn = settings.VideoH264 === false;
    if (turnOn && !await IsSupported()) {
        ShowToast("Este navegador não mostra vídeo. Use Chrome ou Edge atualizados.", 7000);
        return;
    }
    settings.VideoH264 = turnOn;
    SetSettings(settings);
    ViewerApp.Settings = settings;
    if (turnOn) {
        const codec = await PreferredCodec();
        await ViewerApp.MessageSender.SendVideoCodec(codec, true);
    }
    else {
        await FallBack(null);
    }
    UpdateButton();
}

/** Resposta do computador: o formato em uso. */
export function HandleState(state: VideoCodecDto) {
    if (state.Codec == "h264" || state.Codec == "hevc") {
        if (currentCodec != state.Codec) {
            // Trocou de formato: o decodificador precisa ser outro.
            CloseDecoder();
            currentCodec = state.Codec;
        }
        active = true;
        encoderName = state.Encoder;
        EnsureDecoder();
    }
    else {
        // Sem vídeo (codificador indisponível): segue em JPEG sem incomodar o técnico.
        active = false;
        CloseDecoder();
        if (state.Message) {
            console.info(state.Message);
        }
    }
    UpdateButton();
}

/** Quadro H.264 recebido no fluxo da tela. */
export function Decode(data: ArrayBuffer, isKeyFrame: boolean, timestampMs: number) {
    if (!BrowserHasDecoder()) {
        FallBack(null);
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
