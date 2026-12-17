import { ViewerApp } from "./App.js";
import { ProcessDirectFrame } from "./CaptureProcessor.js";
import { ShowToast } from "./UI.js";
import * as VideoStream from "./VideoStream.js";
const FrameTag = 1;
const DtoTag = 2;
let peer = null;
let channel = null;
let frameParts = [];
let pendingCandidates = [];
let remoteSet = false;
let wasOpen = false;
// Um quadro por vez, na ordem em que chegaram.
let frameQueue = Promise.resolve();
export function IsDirect() {
    return (channel === null || channel === void 0 ? void 0 : channel.readyState) == "open";
}
export async function Start() {
    Stop();
    if (typeof RTCPeerConnection === "undefined") {
        return;
    }
    let config;
    try {
        config = JSON.parse(await ViewerApp.ViewerHubConnection.Connection.invoke("GetRtcConfig"));
    }
    catch (_a) {
        return;
    }
    if (!(config === null || config === void 0 ? void 0 : config.Enabled)) {
        return;
    }
    const iceServers = (config.IceServers || []).map(x => ({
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
    dc.onmessage = ev => HandleMessage(ev.data);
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
export async function HandleSignal(kind, payload) {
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
            const candidate = JSON.parse(payload);
            if (!(candidate === null || candidate === void 0 ? void 0 : candidate.candidate)) {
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
export function Stop() {
    const pc = peer;
    peer = null;
    try {
        channel === null || channel === void 0 ? void 0 : channel.close();
    }
    catch (_a) { }
    try {
        pc === null || pc === void 0 ? void 0 : pc.close();
    }
    catch (_b) { }
    channel = null;
    frameParts = [];
    pendingCandidates = [];
    remoteSet = false;
}
function Signal(kind, payload) {
    var _a;
    (_a = ViewerApp.ViewerHubConnection.Connection) === null || _a === void 0 ? void 0 : _a.invoke("SendRtcSignal", kind, payload).catch(err => console.warn("Direct connection signal not sent.", err));
}
function HandleMessage(data) {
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
//# sourceMappingURL=DirectConnection.js.map