import { ViewerApp } from "./App.js";
import { StreamingState } from "./Models/StreamingState.js";
import { Screen2DContext } from "./UI.js";
import { GetUint64 } from "./Utilities.js";
import * as VideoStream from "./VideoStream.js";

const FrameHeaderSize = 28;


// Quadros de vídeo que chegam atrasados por outro caminho (servidor x conexão direta) são
// descartados: decodificar um quadro antigo depois de um novo estraga a imagem.
let lastVideoTimestamp = 0;

export function ResetVideoOrder() {
    lastVideoTimestamp = 0;
}

async function HandleFrame(header: DataView, imageBlob: Blob): Promise<void> {
    const imageX = header.getFloat32(4, true);
    const imageY = header.getFloat32(8, true);
    const imageWidth = header.getFloat32(12, true);
    const imageHeight = header.getFloat32(16, true);
    const timestamp = GetUint64(header, 20, true);

    if (imageX < 0) {
        // Vídeo (H.264/H.265): X = -1, Y = 1 no quadro-chave.
        const isKeyFrame = imageY > 0;
        if (!isKeyFrame && timestamp < lastVideoTimestamp) {
            ViewerApp.MessageSender.SendFrameReceived(timestamp);
            VideoStream.WaitForKeyFrame();
            return;
        }
        lastVideoTimestamp = Math.max(lastVideoTimestamp, timestamp);
        const data = await imageBlob.arrayBuffer();
        VideoStream.Decode(data, isKeyFrame, timestamp);
        ViewerApp.MessageSender.SendFrameReceived(timestamp);
        return;
    }

    const bitmap = await createImageBitmap(imageBlob);
    Screen2DContext.drawImage(bitmap, imageX, imageY, imageWidth, imageHeight);
    bitmap.close();
    ViewerApp.MessageSender.SendFrameReceived(timestamp);
}

/** Conexão direta (beta): um quadro inteiro, com cabeçalho. */
export async function ProcessDirectFrame(frame: Blob): Promise<void> {
    try {
        if (frame.size < FrameHeaderSize) {
            return;
        }
        const header = new DataView(await frame.slice(0, FrameHeaderSize).arrayBuffer());
        const imageSize = header.getInt32(0, true);
        if (frame.size - FrameHeaderSize < imageSize) {
            return;
        }
        await HandleFrame(header, frame.slice(FrameHeaderSize, FrameHeaderSize + imageSize));
    }
    catch (ex) {
        console.error("Direct frame processing error.", ex);
    }
}

export async function ProcessStream(streamingState: StreamingState): Promise<void> {
    if (streamingState.StreamEnded) {
        return;
    }

    try {
        const chunks = streamingState.ReceivedChunks.splice(0);
        if (chunks.length > 0) {
            streamingState.Buffer = new Blob([streamingState.Buffer, ...chunks]);
        }

        // Processa todos os quadros completos (a 60 quadros/s podem chegar vários por vez).
        for (let i = 0; i < 30; i++) {
            const bufferSize = streamingState.Buffer.size;
            if (bufferSize < FrameHeaderSize) {
                break;
            }

            const header = new DataView(await streamingState.Buffer.slice(0, FrameHeaderSize).arrayBuffer());
            const imageSize = header.getInt32(0, true);

            if (bufferSize - FrameHeaderSize < imageSize) {
                break;
            }

            const imageBlob = streamingState.Buffer.slice(FrameHeaderSize, FrameHeaderSize + imageSize);
            streamingState.Buffer = streamingState.Buffer.slice(FrameHeaderSize + imageSize);
            await HandleFrame(header, imageBlob);
        }
    }
    catch (ex) {
        console.error("Capture processing error.  Resetting stream buffer.", ex);
        streamingState.Buffer = new Blob();
    }
    finally {
        requestAnimationFrame(() => {
            ProcessStream(streamingState);
        });
    }
}
