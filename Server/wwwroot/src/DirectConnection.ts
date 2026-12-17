import { ViewerApp } from "./App.js";
import { ProcessDirectFrame } from "./CaptureProcessor.js";
import { ShowToast } from "./UI.js";
import * as VideoStream from "./VideoStream.js";

/**
 * Conexão direta (beta): a imagem e o som vêm do computador direto para este navegador (WebRTC),
 * sem passar pelo servidor. A negociação passa pelo servidor, que só deixa este visualizador
 * falar com o computador desta sessão. Teclado e mouse continuam indo pelo servidor.
 * Se o canal não abrir (ou cair), tudo continua pelo servidor.
 */

interface RtcConfig {
    Enabled: boolean;
    IceServers: { Urls: string[]; Username?: string; Credential?: string }[];
}

const FrameTag = 1;
const DtoTag = 2;

let peer: RTCPeerConnection | null = null;
let channel: RTCDataChannel | null = null;
let frameParts: ArrayBuffer[] = [];
let pendingCandidates: RTCIceCandidateInit[] = [];
let remoteSet = false;
let wasOpen = false;
// Um quadro por vez, na ordem em que chegaram.
let frameQueue: Promise<void> = Promise.resolve();

export function IsDirect(): boolean {
    return channel?.readyState == "open";
}

export async function Start(): Promise<void> {
    Stop();
    if (typeof RTCPeerConnection === "undefined") {
        return;
    }

    let config: RtcConfig;
    try {
        config = JSON.parse(await ViewerApp.ViewerHubConnection.Connection.invoke<string>("GetRtcConfig"));
    }
    catch {
        return;
    }
    if (!config?.Enabled) {
        return;
    }

    const iceServers: RTCIceServer[] = (config.IceServers || []).map(x => ({
        urls: x.Urls,
        username: x.Username || undefined,
        credential: x.Credential || undefined
    }));

    const pc = new RTCPeerConnection({ iceServers });
    peer = pc;
    remoteSet = false;
    pendingCandidates = [];

    const dc = pc.createDataChannel("remotely", { ordered: true });
    dc.binaryType = "arraybuffer";
    channel = dc;

    dc.onopen = () => {
        wasOpen = true;
        VideoStream.WaitForKeyFrame();
        ShowToast("Conexão direta ativa: a imagem vem direto do computador.");
    };
    dc.onclose = () => {
        if (wasOpen && peer === pc) {
            ShowToast("Conexão direta encerrada. A imagem continua pelo servidor.");
        }
        if (wasOpen) {
            VideoStream.WaitForKeyFrame();
        }
        wasOpen = false;
    };
    dc.onmessage = ev => HandleMessage(ev.data as ArrayBuffer);

    pc.onicecandidate = ev => {
        if (ev.candidate && peer === pc) {
            Signal("candidate", JSON.stringify(ev.candidate.toJSON()));
        }
    };
    pc.onconnectionstatechange = () => {
        if (pc.connectionState == "failed" && peer === pc) {
            Stop();
        }
    };

    try {
        const offer = await pc.createOffer();
        await pc.setLocalDescription(offer);
        Signal("offer", JSON.stringify({ type: offer.type, sdp: offer.sdp }));
    }
    catch (ex) {
        console.warn("Direct connection offer failed.", ex);
        Stop();
    }
}

export async function HandleSignal(kind: string, payload: string): Promise<void> {
    const pc = peer;
    if (!pc) {
        return;
    }
    try {
        if (kind == "answer") {
            const answer = JSON.parse(payload);
            await pc.setRemoteDescription({ type: "answer", sdp: answer.sdp });
            remoteSet = true;
            for (const candidate of pendingCandidates.splice(0)) {
                await pc.addIceCandidate(candidate);
            }
        }
        else if (kind == "candidate") {
            const candidate = JSON.parse(payload) as RTCIceCandidateInit;
            if (!candidate?.candidate) {
                return;
            }
            if (remoteSet) {
                await pc.addIceCandidate(candidate);
            }
            else {
                pendingCandidates.push(candidate);
            }
        }
    }
    catch (ex) {
        console.warn("Direct connection signal failed.", ex);
    }
}

export function Stop(): void {
    const pc = peer;
    peer = null;
    try { channel?.close(); } catch { }
    try { pc?.close(); } catch { }
    channel = null;
    frameParts = [];
    pendingCandidates = [];
    remoteSet = false;
}

function Signal(kind: string, payload: string) {
    ViewerApp.ViewerHubConnection.Connection?.invoke("SendRtcSignal", kind, payload)
        .catch(err => console.warn("Direct connection signal not sent.", err));
}

function HandleMessage(data: ArrayBuffer) {
    if (!(data instanceof ArrayBuffer) || data.byteLength < 2) {
        return;
    }
    const bytes = new Uint8Array(data);
    if (bytes[0] == FrameTag) {
        frameParts.push(data.slice(2));
        if (bytes[1] == 1) {
            const frame = new Blob(frameParts);
            frameParts = [];
            frameQueue = frameQueue.then(() => ProcessDirectFrame(frame));
        }
    }
    else if (bytes[0] == DtoTag) {
        ViewerApp.DtoMessageHandler.ParseBinaryMessage(data.slice(1));
    }
}
