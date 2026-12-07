/**
 * Som do computador remoto. Os pacotes novos ("RA", IMA ADPCM de 16 bits, ver AudioPackets.cs) são
 * tocados numa fila contínua: cada um começa exatamente onde o anterior termina, com uma folga pequena
 * para a variação da rede. Antes cada pedaço tocava assim que chegava, e o som picotava.
 * Pacotes WAV ("RIFF") de clientes antigos continuam funcionando.
 */

const IndexTable = [-1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8];
const StepTable = [
    7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97,
    107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724,
    796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026,
    4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500,
    20350, 22385, 24623, 27086, 29794, 32767
];

const HeaderSize = 12;
const ChannelHeaderSize = 4;
/** Folga ao (re)começar: absorve a variação da rede sem atrasar muito o som em relação à imagem. */
const StartDelaySeconds = 0.12;
/** Atraso máximo acumulado: passou disso, descarta e recomeça perto do agora. */
const MaxLagSeconds = 0.6;

export interface DecodedAudio {
    channels: number;
    sampleRate: number;
    /** Um Float32Array por canal, de -1 a 1. */
    data: Float32Array[];
}

export function IsAdpcmPacket(buffer: Uint8Array): boolean {
    return buffer.length >= HeaderSize && buffer[0] == 0x52 && buffer[1] == 0x41 && buffer[2] == 1;
}

/** Decodifica um pacote "RA" (mesmo algoritmo de AudioPackets.Decode). Null se estiver quebrado. */
export function DecodeAdpcm(buffer: Uint8Array): DecodedAudio | null {
    if (!IsAdpcmPacket(buffer)) {
        return null;
    }
    const view = new DataView(buffer.buffer, buffer.byteOffset, buffer.byteLength);
    const channels = buffer[3];
    const sampleRate = view.getUint32(4, true);
    const frames = view.getUint32(8, true);
    const channelBytes = (frames + 1) >> 1;
    if (channels < 1 || channels > 2 || sampleRate <= 0 ||
        buffer.length < HeaderSize + channels * (ChannelHeaderSize + channelBytes)) {
        return null;
    }

    const data: Float32Array[] = [];
    for (let c = 0; c < channels; c++) {
        const headerOffset = HeaderSize + c * ChannelHeaderSize;
        let predictor = view.getInt16(headerOffset, true);
        let index = Math.min(88, Math.max(0, buffer[headerOffset + 2]));
        const dataOffset = HeaderSize + channels * ChannelHeaderSize + c * channelBytes;
        const output = new Float32Array(frames);
        for (let i = 0; i < frames; i++) {
            const byte = buffer[dataOffset + (i >> 1)];
            const nibble = (i & 1) == 0 ? byte & 0x0F : byte >> 4;
            const step = StepTable[index];
            let delta = step >> 3;
            if (nibble & 4) delta += step;
            if (nibble & 2) delta += step >> 1;
            if (nibble & 1) delta += step >> 2;
            predictor += (nibble & 8) ? -delta : delta;
            predictor = Math.min(32767, Math.max(-32768, predictor));
            index = Math.min(88, Math.max(0, index + IndexTable[nibble]));
            output[i] = predictor / 32768;
        }
        data.push(output);
    }
    return { channels, sampleRate, data };
}

export const Sound = new class {
    private _context: AudioContext;
    private _gain: GainNode;
    private _nextTime = 0;

    Init() {
        if (this._context) {
            // Navegadores começam o som suspenso até um clique: o botão "Áudio" é esse clique.
            this._context.resume().catch(() => { });
            return;
        }

        const Context = window.AudioContext || window["webkitAudioContext"];
        if (!Context) {
            return;
        }
        this._context = new Context();
        this._gain = this._context.createGain();
        this._gain.connect(this._context.destination);
        this._nextTime = 0;
    }

    /** Recomeça a fila (ao desligar o áudio): o próximo pacote não herda atraso antigo. */
    Reset() {
        this._nextTime = 0;
    }

    async Play(buffer: Uint8Array) {
        if (!this._context) {
            return;
        }

        let audioBuffer: AudioBuffer | null = null;
        try {
            if (IsAdpcmPacket(buffer)) {
                const decoded = DecodeAdpcm(buffer);
                if (!decoded || decoded.data[0].length == 0) {
                    return;
                }
                audioBuffer = this._context.createBuffer(decoded.channels, decoded.data[0].length, decoded.sampleRate);
                decoded.data.forEach((samples, channel) => audioBuffer.copyToChannel(samples, channel));
            }
            else {
                // Cliente antigo: cada pedaço é um arquivo WAV.
                audioBuffer = await this._context.decodeAudioData(buffer.slice().buffer);
            }
        }
        catch (ex) {
            console.warn("Could not decode audio.", ex);
            return;
        }

        const now = this._context.currentTime;
        if (this._nextTime < now || this._nextTime - now > MaxLagSeconds) {
            // Faltou som (silêncio no computador, rede lenta) ou acumulou atraso: recomeça com uma folga curta.
            this._nextTime = now + StartDelaySeconds;
        }

        const source = this._context.createBufferSource();
        source.buffer = audioBuffer;
        source.connect(this._gain);
        source.start(this._nextTime);
        this._nextTime += audioBuffer.duration;
    }
}
