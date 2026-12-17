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
/** Folga inicial ao (re)começar: absorve a variação da rede sem atrasar muito o som em relação à imagem. */
const StartDelaySeconds = 0.12;
/** Folga máxima: numa rede instável a folga cresce até aqui (som um pouco mais atrasado, mas sem picotar). */
const MaxDelaySeconds = 0.36;
/** Atraso máximo acumulado: passou disso, descarta e recomeça perto do agora. */
const MaxLagSeconds = 0.8;

export interface DecodedAudio {
    channels: number;
    sampleRate: number;
    /** Um Float32Array por canal, de -1 a 1. */
    data: Float32Array[];
}

/** Pacote "RO": quadros Opus de 20 ms (ver OpusPackets.cs), decodificados pelo AudioDecoder do navegador. */
export function IsOpusPacket(buffer: Uint8Array): boolean {
    return buffer.length >= HeaderSize && buffer[0] == 0x52 && buffer[1] == 0x4F && buffer[2] == 1;
}

let opusSupport: Promise<boolean> | null = null;

/** O navegador toca Opus (WebCodecs)? Chrome e Edge atuais sim; sem isso o som vai em ADPCM. */
export function SupportsOpus(): Promise<boolean> {
    if (!opusSupport) {
        opusSupport = (async () => {
            try {
                const Decoder = (window as any).AudioDecoder;
                if (typeof Decoder !== "function") {
                    return false;
                }
                const result = await Decoder.isConfigSupported({ codec: "opus", sampleRate: 48000, numberOfChannels: 2 });
                return !!result?.supported;
            }
            catch {
                return false;
            }
        })();
    }
    return opusSupport;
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
    /** Folga atual (adapta à rede: cresce quando o som falta, volta devagar quando estabiliza). */
    private _delay = StartDelaySeconds;
    private _lastUnderrun = 0;
    private _opusDecoder: any = null;
    private _opusChannels = 0;
    private _opusTimestamp = 0;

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
        this.CloseOpus();
    }

    private CloseOpus() {
        try {
            this._opusDecoder?.close();
        }
        catch { }
        this._opusDecoder = null;
        this._opusChannels = 0;
    }

    /** Decodifica os quadros Opus; cada quadro pronto entra na mesma fila contínua do ADPCM. */
    private PlayOpus(buffer: Uint8Array) {
        const view = new DataView(buffer.buffer, buffer.byteOffset, buffer.byteLength);
        const channels = buffer[3];
        const sampleRate = view.getUint32(4, true);
        const frameMs = view.getUint16(8, true);
        const count = view.getUint16(10, true);
        if (channels < 1 || channels > 2 || sampleRate <= 0) {
            return;
        }

        if (!this._opusDecoder || this._opusChannels != channels || this._opusDecoder.state == "closed") {
            this.CloseOpus();
            const Decoder = (window as any).AudioDecoder;
            this._opusDecoder = new Decoder({
                output: (data: any) => this.PlayDecoded(data),
                error: (e: any) => {
                    console.warn("Opus decoder error.", e);
                    this.CloseOpus();
                }
            });
            this._opusDecoder.configure({ codec: "opus", sampleRate: sampleRate, numberOfChannels: channels });
            this._opusChannels = channels;
        }

        const Chunk = (window as any).EncodedAudioChunk;
        let offset = HeaderSize;
        for (let i = 0; i < count; i++) {
            if (offset + 2 > buffer.length) {
                return;
            }
            const length = view.getUint16(offset, true);
            offset += 2;
            if (offset + length > buffer.length) {
                return;
            }
            this._opusDecoder.decode(new Chunk({
                type: "key",
                timestamp: this._opusTimestamp,
                data: buffer.subarray(offset, offset + length)
            }));
            this._opusTimestamp += frameMs * 1000;
            offset += length;
        }
    }

    private PlayDecoded(data: any) {
        try {
            if (!this._context) {
                return;
            }
            const frames = data.numberOfFrames;
            const channels = data.numberOfChannels;
            const audioBuffer = this._context.createBuffer(channels, frames, data.sampleRate);
            for (let c = 0; c < channels; c++) {
                const samples = new Float32Array(frames);
                data.copyTo(samples, { planeIndex: c, format: "f32-planar" });
                audioBuffer.copyToChannel(samples, c);
            }
            this.Schedule(audioBuffer);
        }
        catch (ex) {
            console.warn("Could not play Opus audio.", ex);
        }
        finally {
            data.close();
        }
    }

    private Schedule(audioBuffer: AudioBuffer) {
        // Som ainda bloqueado pelo navegador (antes do primeiro clique): descarta, para não acumular atraso.
        if (this._context.state !== "running") {
            this._nextTime = 0;
            return;
        }
        const now = this._context.currentTime;
        if (this._nextTime < now) {
            // Faltou som no meio da reprodução (não é o começo depois de silêncio): a rede atrasou.
            // Aumenta a folga para a próxima vez não picotar.
            if (this._nextTime > 0 && now - this._nextTime < 1) {
                this._delay = Math.min(MaxDelaySeconds, this._delay + 0.06);
                this._lastUnderrun = now;
            }
            this._nextTime = now + this._delay;
        }
        else if (this._nextTime - now > MaxLagSeconds) {
            this._nextTime = now + this._delay;
        }
        else if (this._delay > StartDelaySeconds && now - this._lastUnderrun > 20) {
            // 20 s sem faltar som: diminui a folga aos poucos (menos atraso).
            this._delay = Math.max(StartDelaySeconds, this._delay - 0.02);
            this._lastUnderrun = now;
        }
        const source = this._context.createBufferSource();
        source.buffer = audioBuffer;
        source.connect(this._gain);
        source.start(this._nextTime);
        this._nextTime += audioBuffer.duration;
    }

    async Play(buffer: Uint8Array) {
        if (!this._context) {
            return;
        }

        if (IsOpusPacket(buffer)) {
            try {
                this.PlayOpus(buffer);
            }
            catch (ex) {
                console.warn("Could not decode Opus audio.", ex);
                this.CloseOpus();
            }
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

        // Faltou som (silêncio no computador, rede lenta) ou acumulou atraso: a fila recomeça com uma folga curta.
        this.Schedule(audioBuffer);
    }
}
