using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Monitaris.Shared.Utilities;
using static Monitaris.Desktop.Win.Services.Video.MfInterop;

namespace Monitaris.Desktop.Win.Services.Video;

/// <summary>
/// Codificador H.264 pelo Media Foundation do Windows (o mesmo das chamadas de vídeo do Windows).
/// Tenta primeiro o da placa de vídeo (NVIDIA, Intel, AMD) e, se não der, o de software da Microsoft.
/// Entrada BGRA, saída H.264 Annex B com baixa latência e sem quadros B.
/// As chamadas COM vão direto pela tabela de métodos (sem a camada de COM do .NET, que exigia
/// biblioteca de tipos registrada e falhava com 0x80131165). Usar sempre da mesma thread MTA.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class MfH264Encoder : IDisposable
{
    // Categorias, tipos e atributos (mfapi.h / codecapi.h).
    private static readonly Guid MFT_CATEGORY_VIDEO_ENCODER = new("f79eac7d-e545-4387-bdee-d647d7bde42a");
    private static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00AA00389B71");
    private static readonly Guid MFVideoFormat_H264 = new("34363248-0000-0010-8000-00AA00389B71");
    private static readonly Guid MFVideoFormat_HEVC = new("43564548-0000-0010-8000-00AA00389B71");
    private static readonly Guid MFVideoFormat_NV12 = new("3231564E-0000-0010-8000-00AA00389B71");
    private static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MF_MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid MF_MT_FRAME_RATE = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    private static readonly Guid MF_MT_PIXEL_ASPECT_RATIO = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    private static readonly Guid MF_MT_INTERLACE_MODE = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    private static readonly Guid MF_MT_AVG_BITRATE = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    private static readonly Guid MF_MT_MPEG2_PROFILE = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    private static readonly Guid MF_MT_MAX_KEYFRAME_SPACING = new("c16eb52b-73a1-476f-8d62-839d6a020652");
    private static readonly Guid MF_MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    private static readonly Guid MF_MT_MPEG_SEQUENCE_HEADER = new("3c036de7-3ad0-4c9e-9216-ee6d6ac21cb3");
    private static readonly Guid MF_LOW_LATENCY = new("9c27891a-ed7a-40e1-88e8-b22727a024ee");
    private static readonly Guid MF_TRANSFORM_ASYNC = new("f81a699a-649a-497d-8c73-29f8fed6ad7a");
    private static readonly Guid MF_TRANSFORM_ASYNC_UNLOCK = new("e5666d6b-3422-4eb6-a421-da7db1f8e207");
    private static readonly Guid MFT_FRIENDLY_NAME_Attribute = new("314ffbae-5b41-4c95-9c19-4e7d586face3");
    private static readonly Guid CODECAPI_AVEncVideoForceKeyFrame = new("398c1b98-8353-475a-9ef2-8f265d260345");
    private static readonly Guid CODECAPI_AVLowLatencyMode = new("9c27891a-ed7a-40e1-88e8-b22727a024ee");
    private static readonly Guid CODECAPI_AVEncCommonRateControlMode = new("1c0608e9-370c-4710-8a58-cb6181c42423");
    private static readonly Guid CODECAPI_AVEncMPVDefaultBPictureCount = new("8d390aac-dc5c-4200-b57f-814d04babab2");

    private const uint MF_VERSION = 0x00020070;
    private const uint MFT_ENUM_FLAG_SYNCMFT = 0x1;
    private const uint MFT_ENUM_FLAG_ASYNCMFT = 0x2;
    private const uint MFT_ENUM_FLAG_HARDWARE = 0x4;
    private const uint MFT_ENUM_FLAG_LOCALMFT = 0x10;
    private const uint MFT_ENUM_FLAG_SORTANDFILTER = 0x40;
    private const uint MFT_MESSAGE_NOTIFY_BEGIN_STREAMING = 0x10000000;
    private const uint MFT_MESSAGE_NOTIFY_END_STREAMING = 0x10000001;
    private const uint MFT_MESSAGE_NOTIFY_START_OF_STREAM = 0x10000003;
    private const uint MFT_OUTPUT_STREAM_PROVIDES_SAMPLES = 0x100;
    private const uint MFT_OUTPUT_STREAM_CAN_PROVIDE_SAMPLES = 0x200;
    private const uint METransformNeedInput = 601;
    private const uint METransformHaveOutput = 602;
    private const uint MF_EVENT_FLAG_NO_WAIT = 0x1;
    private const int MF_E_TRANSFORM_NEED_MORE_INPUT = unchecked((int)0xC00D6D72);
    private const int MF_E_TRANSFORM_STREAM_CHANGE = unchecked((int)0xC00D6D61);
    private const int MF_E_NO_EVENTS_AVAILABLE = unchecked((int)0xC00D3E80);
    private const int MF_E_NOTACCEPTING = unchecked((int)0xC00D36B5);
    private const int MF_E_INVALIDMEDIATYPE = unchecked((int)0xC00D36B4);
    private const uint eAVEncH264VProfile_Base = 66;
    private const uint eAVEncH265VProfile_Main_420_8 = 1;
    private const uint eAVEncCommonRateControlMode_LowDelayVBR = 4;

    private static readonly object _startupLock = new();
    private static bool _started;

    private readonly int _bitrate;
    private readonly int _frameRate;
    private readonly bool _allowHardware;
    private readonly bool _hevc;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private IntPtr _activate;
    private IntPtr _transform;
    private IntPtr _events;
    private IntPtr _codecApi;
    private bool _async;
    private bool _providesSamples;
    private int _outputBufferSize;
    private int _pendingNeedInput;
    private byte[] _sequenceHeader = [];

    /// <param name="hevc">H.265 em vez de H.264 (só codificador da placa de vídeo).</param>
    public MfH264Encoder(int width, int height, int bitrate, int frameRate, bool allowHardware = true, bool hevc = false)
    {
        Width = width;
        Height = height;
        _bitrate = bitrate;
        _frameRate = Math.Clamp(frameRate, 5, 60);
        _allowHardware = allowHardware;
        _hevc = hevc;
        Open();
    }

    public int Width { get; }
    public int Height { get; }
    public int Bitrate => _bitrate;
    public int FrameRate => _frameRate;
    public string Name { get; private set; } = string.Empty;
    public bool IsHardware { get; private set; }

    /// <summary>Codificadores H.264 instalados (placa de vídeo primeiro), para diagnóstico e testes.</summary>
    public static List<string> ListEncoders(bool allowHardware = true, bool hevc = false)
    {
        EnsureStarted();
        using var candidates = new Candidates(allowHardware, hevc);
        return candidates.List.Select(x => (x.Hardware ? "hardware: " : "software: ") + x.Name).ToList();
    }

    public static bool IsAvailable()
    {
        try
        {
            return ListEncoders().Count > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>A placa de vídeo tem codificador H.265 (HEVC).</summary>
    public static bool IsHevcAvailable()
    {
        try
        {
            return ListEncoders(true, hevc: true).Count > 0;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose() => Close();

    /// <summary>Codifica a tela (BGRA) e devolve o H.264 produzido (pode vir vazio).</summary>
    public byte[] Encode(IntPtr bgra, int stride, bool forceKeyFrame, out bool isKeyFrame)
    {
        if (_transform == IntPtr.Zero)
        {
            throw new ObjectDisposedException(nameof(MfH264Encoder));
        }

        if (forceKeyFrame && !SetCodecValue(CODECAPI_AVEncVideoForceKeyFrame, VARIANT.UInt32(1)))
        {
            // Sem suporte a pedir quadro-chave: recomeça o fluxo (o primeiro quadro é sempre chave).
            Close();
            Open();
        }

        var sample = CreateInputSample(bgra, stride);
        var output = new List<byte[]>();
        try
        {
            if (_async)
            {
                EncodeAsync(sample, output);
            }
            else
            {
                EncodeSync(sample, output);
            }
        }
        finally
        {
            Release(ref sample);
        }

        var data = Concat(output);
        isKeyFrame = data.Length > 0 && VideoFrames.IsKeyFrame(data, _hevc);
        if (isKeyFrame && !VideoFrames.HasParameterSets(data, _hevc) && _sequenceHeader.Length > 0)
        {
            // Alguns codificadores só põem o SPS/PPS no tipo de saída: o navegador precisa dele no fluxo.
            data = [.. _sequenceHeader, .. data];
        }
        return data;
    }

    private static void EnsureStarted()
    {
        lock (_startupLock)
        {
            if (_started)
            {
                return;
            }
            Check(MFStartup(MF_VERSION, 0), "MFStartup");
            _started = true;
        }
    }

    private void Open()
    {
        EnsureStarted();
        var errors = new List<string>();
        using var candidates = new Candidates(_allowHardware, _hevc);
        var codecName = _hevc ? "H.265" : "H.264";
        foreach (var candidate in candidates.List)
        {
            try
            {
                Configure(candidate.Activate);
                _activate = candidates.Keep(candidate.Activate);
                IsHardware = candidate.Hardware;
                Name = candidate.Hardware ? $"{codecName} por hardware ({candidate.Name})" : $"{codecName} por software (Windows)";
                return;
            }
            catch (Exception ex)
            {
                errors.Add($"{candidate.Name}: {ex.Message}");
                Close();
                // O Close não libera o "activate" que ainda é da lista; só desliga o objeto criado.
                Call(candidate.Activate, Activate_ShutdownObject);
            }
        }
        throw new InvalidOperationException(errors.Count == 0
            ? $"Nenhum codificador {codecName} encontrado no Windows."
            : $"Nenhum codificador {codecName} aceitou a tela: " + string.Join("; ", errors));
    }

    private void Configure(IntPtr activate)
    {
        var iid = IID_IMFTransform;
        var transform = IntPtr.Zero;
        Check(Call(activate, Activate_ActivateObject, (IntPtr)(&iid), (IntPtr)(&transform)), "ActivateObject");
        _transform = transform;

        var attributes = IntPtr.Zero;
        if (Call(_transform, Transform_GetAttributes, (IntPtr)(&attributes)) == 0 && attributes != IntPtr.Zero)
        {
            try
            {
                if (GetUInt32(attributes, MF_TRANSFORM_ASYNC, out var isAsync) == 0 && isAsync == 1)
                {
                    Check(SetUInt32(attributes, MF_TRANSFORM_ASYNC_UNLOCK, 1), "MF_TRANSFORM_ASYNC_UNLOCK");
                    _async = true;
                }
                SetUInt32(attributes, MF_LOW_LATENCY, 1);
            }
            finally
            {
                Release(ref attributes);
            }
        }

        _codecApi = QueryInterface(_transform, IID_ICodecAPI);
        if (_codecApi != IntPtr.Zero)
        {
            SetCodecValue(CODECAPI_AVLowLatencyMode, VARIANT.Bool(true));
            if (!SetCodecValue(CODECAPI_AVEncCommonRateControlMode, VARIANT.UInt32(eAVEncCommonRateControlMode_LowDelayVBR)))
            {
                SetCodecValue(CODECAPI_AVEncCommonRateControlMode, VARIANT.UInt32(0)); // CBR
            }
            SetCodecValue(CODECAPI_AVEncMPVDefaultBPictureCount, VARIANT.UInt32(0));
        }

        // Saída antes da entrada (exigência dos codificadores). Perfil Baseline primeiro; se recusar, o padrão dele.
        if (SetOutputType(withProfile: true) != 0)
        {
            Check(SetOutputType(withProfile: false), "SetOutputType");
        }
        Check(SetInputType(), "SetInputType (NV12)");

        if (_async)
        {
            _events = QueryInterface(_transform, IID_IMFMediaEventGenerator);
            if (_events == IntPtr.Zero)
            {
                throw new InvalidOperationException("O codificador assíncrono não tem fila de eventos.");
            }
        }

        MFT_OUTPUT_STREAM_INFO info = default;
        Check(Call(_transform, Transform_GetOutputStreamInfo, 0u, (IntPtr)(&info)), "GetOutputStreamInfo");
        _providesSamples = (info.dwFlags & (MFT_OUTPUT_STREAM_PROVIDES_SAMPLES | MFT_OUTPUT_STREAM_CAN_PROVIDE_SAMPLES)) != 0;
        _outputBufferSize = (int)Math.Max(info.cbSize, (uint)(Width * Height * 2));
        ReadSequenceHeader();

        // Avisos de início: opcionais nos síncronos (o de software da Microsoft recusa o "flush" antes do
        // primeiro quadro, com E_FAIL), obrigatórios nos assíncronos para começarem a pedir entrada.
        Call(_transform, Transform_ProcessMessage, MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, IntPtr.Zero);
        var started = Call(_transform, Transform_ProcessMessage, MFT_MESSAGE_NOTIFY_START_OF_STREAM, IntPtr.Zero);
        if (_async)
        {
            Check(started, "StartOfStream");
        }
        _pendingNeedInput = 0;
    }

    private void FillVideoType(IntPtr type, Guid subtype)
    {
        Check(SetGuid(type, MF_MT_MAJOR_TYPE, MFMediaType_Video), "MF_MT_MAJOR_TYPE");
        Check(SetGuid(type, MF_MT_SUBTYPE, subtype), "MF_MT_SUBTYPE");
        Check(SetUInt64(type, MF_MT_FRAME_SIZE, ((ulong)Width << 32) | (uint)Height), "MF_MT_FRAME_SIZE");
        Check(SetUInt64(type, MF_MT_FRAME_RATE, ((ulong)_frameRate << 32) | 1), "MF_MT_FRAME_RATE");
        Check(SetUInt64(type, MF_MT_PIXEL_ASPECT_RATIO, (1UL << 32) | 1), "MF_MT_PIXEL_ASPECT_RATIO");
        Check(SetUInt32(type, MF_MT_INTERLACE_MODE, 2), "MF_MT_INTERLACE_MODE");
    }

    private int SetOutputType(bool withProfile)
    {
        Check(MFCreateMediaType(out var type), "MFCreateMediaType");
        try
        {
            FillVideoType(type, _hevc ? MFVideoFormat_HEVC : MFVideoFormat_H264);
            Check(SetUInt32(type, MF_MT_AVG_BITRATE, (uint)_bitrate), "MF_MT_AVG_BITRATE");
            SetUInt32(type, MF_MT_MAX_KEYFRAME_SPACING, (uint)(_frameRate * 10));
            if (withProfile)
            {
                SetUInt32(type, MF_MT_MPEG2_PROFILE, _hevc ? eAVEncH265VProfile_Main_420_8 : eAVEncH264VProfile_Base);
            }
            return Call(_transform, Transform_SetOutputType, 0u, type, 0u);
        }
        finally
        {
            Release(ref type);
        }
    }

    private int SetInputType()
    {
        Check(MFCreateMediaType(out var type), "MFCreateMediaType");
        try
        {
            FillVideoType(type, MFVideoFormat_NV12);
            SetUInt32(type, MF_MT_DEFAULT_STRIDE, (uint)Width);
            if (Call(_transform, Transform_SetInputType, 0u, type, 0u) == 0)
            {
                return 0;
            }
        }
        finally
        {
            Release(ref type);
        }

        // Alguns codificadores só aceitam um dos tipos que eles mesmos oferecem: procura o NV12 da lista.
        for (uint index = 0; index < 64; index++)
        {
            var available = IntPtr.Zero;
            if (Call(_transform, Transform_GetInputAvailableType, 0u, index, (IntPtr)(&available)) != 0 || available == IntPtr.Zero)
            {
                break;
            }
            try
            {
                if (GetGuid(available, MF_MT_SUBTYPE, out var subtype) == 0 && subtype == MFVideoFormat_NV12)
                {
                    SetUInt64(available, MF_MT_FRAME_SIZE, ((ulong)Width << 32) | (uint)Height);
                    SetUInt64(available, MF_MT_FRAME_RATE, ((ulong)_frameRate << 32) | 1);
                    return Call(_transform, Transform_SetInputType, 0u, available, 0u);
                }
            }
            finally
            {
                Release(ref available);
            }
        }
        return MF_E_INVALIDMEDIATYPE;
    }

    private void ReadSequenceHeader()
    {
        _sequenceHeader = [];
        var type = IntPtr.Zero;
        if (Call(_transform, Transform_GetOutputCurrentType, 0u, (IntPtr)(&type)) != 0 || type == IntPtr.Zero)
        {
            return;
        }
        try
        {
            _sequenceHeader = GetBlob(type, MF_MT_MPEG_SEQUENCE_HEADER);
        }
        finally
        {
            Release(ref type);
        }
    }

    private bool SetCodecValue(Guid api, VARIANT value)
    {
        if (_codecApi == IntPtr.Zero)
        {
            return false;
        }
        return Call(_codecApi, CodecApi_SetValue, (IntPtr)(&api), (IntPtr)(&value)) == 0;
    }

    private IntPtr CreateInputSample(IntPtr bgra, int stride)
    {
        var size = Width * Height * 3 / 2;
        Check(MFCreateMemoryBuffer((uint)size, out var buffer), "MFCreateMemoryBuffer");
        try
        {
            var pointer = IntPtr.Zero;
            Check(Call(buffer, Buffer_Lock, (IntPtr)(&pointer), IntPtr.Zero, IntPtr.Zero), "Lock");
            try
            {
                var source = new ReadOnlySpan<byte>((void*)bgra, stride * Height);
                var target = new Span<byte>((void*)pointer, size);
                VideoFrames.BgraToNv12(source, stride, Width, Height, target);
            }
            finally
            {
                Call(buffer, Buffer_Unlock);
            }
            Check(Call(buffer, Buffer_SetCurrentLength, (uint)size), "SetCurrentLength");

            Check(MFCreateSample(out var sample), "MFCreateSample");
            try
            {
                Check(Call(sample, Sample_AddBuffer, buffer), "AddBuffer");
                Call(sample, Sample_SetSampleTime, _clock.Elapsed.Ticks);
                Call(sample, Sample_SetSampleDuration, TimeSpan.TicksPerSecond / _frameRate);
                return sample;
            }
            catch
            {
                Release(ref sample);
                throw;
            }
        }
        finally
        {
            Release(ref buffer);
        }
    }

    private void EncodeSync(IntPtr sample, List<byte[]> output)
    {
        var hr = Call(_transform, Transform_ProcessInput, 0u, sample, 0u);
        if (hr == MF_E_NOTACCEPTING)
        {
            DrainSync(output);
            hr = Call(_transform, Transform_ProcessInput, 0u, sample, 0u);
        }
        Check(hr, "ProcessInput");
        DrainSync(output);
    }

    private void DrainSync(List<byte[]> output)
    {
        for (var i = 0; i < 16; i++)
        {
            var hr = ProcessOutput(output);
            if (hr == MF_E_TRANSFORM_NEED_MORE_INPUT)
            {
                return;
            }
            Check(hr, "ProcessOutput");
        }
    }

    /// <summary>
    /// Codificadores de placa de vídeo são assíncronos: avisam por evento quando aceitam entrada
    /// e quando têm saída. Aqui os eventos são lidos sem bloquear, com espera curta.
    /// </summary>
    private void EncodeAsync(IntPtr sample, List<byte[]> output)
    {
        var deadline = _clock.ElapsedMilliseconds + 250;
        while (_pendingNeedInput == 0)
        {
            if (!PumpEvents(output) && _clock.ElapsedMilliseconds > deadline)
            {
                // O codificador ainda não pediu entrada: descarta este quadro (vem outro logo).
                return;
            }
            if (_pendingNeedInput == 0)
            {
                Thread.Sleep(1);
            }
        }

        _pendingNeedInput--;
        Check(Call(_transform, Transform_ProcessInput, 0u, sample, 0u), "ProcessInput");

        // Espera a saída deste quadro um pouco (baixa latência costuma devolver em poucos ms).
        var before = output.Count;
        deadline = _clock.ElapsedMilliseconds + 60;
        while (output.Count == before && _clock.ElapsedMilliseconds < deadline)
        {
            if (!PumpEvents(output))
            {
                Thread.Sleep(1);
            }
        }
    }

    /// <summary>Trata os eventos pendentes. Devolve verdadeiro se tratou algum.</summary>
    private bool PumpEvents(List<byte[]> output)
    {
        var handled = false;
        while (true)
        {
            var mediaEvent = IntPtr.Zero;
            var hr = Call(_events, EventGen_GetEvent, MF_EVENT_FLAG_NO_WAIT, (IntPtr)(&mediaEvent));
            if (hr == MF_E_NO_EVENTS_AVAILABLE || (hr >= 0 && mediaEvent == IntPtr.Zero))
            {
                return handled;
            }
            Check(hr, "GetEvent");
            try
            {
                uint type = 0;
                Call(mediaEvent, Event_GetType, (IntPtr)(&type));
                if (type == METransformNeedInput)
                {
                    _pendingNeedInput++;
                }
                else if (type == METransformHaveOutput)
                {
                    var result = ProcessOutput(output);
                    if (result != MF_E_TRANSFORM_NEED_MORE_INPUT)
                    {
                        Check(result, "ProcessOutput");
                    }
                }
                handled = true;
            }
            finally
            {
                Release(ref mediaEvent);
            }
        }
    }

    private int ProcessOutput(List<byte[]> output)
    {
        var ownSample = IntPtr.Zero;
        var buffer = new MFT_OUTPUT_DATA_BUFFER();
        if (!_providesSamples)
        {
            Check(MFCreateSample(out ownSample), "MFCreateSample");
            Check(MFCreateMemoryBuffer((uint)_outputBufferSize, out var memory), "MFCreateMemoryBuffer");
            Call(ownSample, Sample_AddBuffer, memory);
            Release(ref memory);
            buffer.pSample = ownSample;
        }

        try
        {
            uint status = 0;
            var hr = Call(_transform, Transform_ProcessOutput, 0u, 1u, (IntPtr)(&buffer), (IntPtr)(&status));
            if (hr == MF_E_TRANSFORM_STREAM_CHANGE)
            {
                // O codificador mudou o formato de saída (ex.: definiu o nível): aceita o novo e segue.
                var type = IntPtr.Zero;
                if (Call(_transform, Transform_GetOutputAvailableType, 0u, 0u, (IntPtr)(&type)) == 0 && type != IntPtr.Zero)
                {
                    Call(_transform, Transform_SetOutputType, 0u, type, 0u);
                    Release(ref type);
                }
                ReadSequenceHeader();
                return 0;
            }
            if (hr != 0)
            {
                return hr;
            }
            if (buffer.pSample != IntPtr.Zero)
            {
                output.Add(ReadSample(buffer.pSample));
            }
            return 0;
        }
        finally
        {
            // Amostra nossa: liberada uma vez (a referência do MFCreateSample).
            // Amostra do codificador: a referência que ele nos entregou.
            if (buffer.pSample != IntPtr.Zero && buffer.pSample != ownSample)
            {
                Marshal.Release(buffer.pSample);
            }
            Release(ref ownSample);
            Release(ref buffer.pEvents);
        }
    }

    private static byte[] ReadSample(IntPtr sample)
    {
        var buffer = IntPtr.Zero;
        Check(Call(sample, Sample_ConvertToContiguousBuffer, (IntPtr)(&buffer)), "ConvertToContiguousBuffer");
        try
        {
            var pointer = IntPtr.Zero;
            uint length = 0;
            Check(Call(buffer, Buffer_Lock, (IntPtr)(&pointer), IntPtr.Zero, (IntPtr)(&length)), "Lock");
            try
            {
                var data = new byte[length];
                Marshal.Copy(pointer, data, 0, (int)length);
                return data;
            }
            finally
            {
                Call(buffer, Buffer_Unlock);
            }
        }
        finally
        {
            Release(ref buffer);
        }
    }

    private void Close()
    {
        if (_transform != IntPtr.Zero)
        {
            Call(_transform, Transform_ProcessMessage, MFT_MESSAGE_NOTIFY_END_STREAMING, IntPtr.Zero);
        }
        if (_activate != IntPtr.Zero)
        {
            Call(_activate, Activate_ShutdownObject);
        }
        Release(ref _events);
        Release(ref _codecApi);
        Release(ref _transform);
        Release(ref _activate);
        _async = false;
        _pendingNeedInput = 0;
    }

    private static byte[] Concat(List<byte[]> parts)
    {
        if (parts.Count == 1)
        {
            return parts[0];
        }
        var result = new byte[parts.Sum(x => x.Length)];
        var offset = 0;
        foreach (var part in parts)
        {
            Buffer.BlockCopy(part, 0, result, offset, part.Length);
            offset += part.Length;
        }
        return result;
    }

    private static void Check(int hr, string what)
    {
        if (hr < 0)
        {
            throw new COMException($"{what} falhou (0x{hr:X8})", hr);
        }
    }

    private readonly record struct Candidate(IntPtr Activate, string Name, bool Hardware);

    /// <summary>Codificadores H.264 instalados, na ordem de preferência (placa de vídeo primeiro).</summary>
    private sealed class Candidates : IDisposable
    {
        private readonly HashSet<IntPtr> _kept = [];

        public Candidates(bool allowHardware, bool hevc = false)
        {
            var output = new MFT_REGISTER_TYPE_INFO { guidMajorType = MFMediaType_Video, guidSubtype = hevc ? MFVideoFormat_HEVC : MFVideoFormat_H264 };
            if (allowHardware)
            {
                Add(MFT_ENUM_FLAG_HARDWARE | MFT_ENUM_FLAG_ASYNCMFT | MFT_ENUM_FLAG_SORTANDFILTER, true, ref output);
            }
            // H.265 por software é lento demais para a tela: só o da placa de vídeo.
            if (!hevc)
            {
                Add(MFT_ENUM_FLAG_SYNCMFT | MFT_ENUM_FLAG_LOCALMFT | MFT_ENUM_FLAG_SORTANDFILTER, false, ref output);
            }
        }

        public List<Candidate> List { get; } = [];

        /// <summary>Fica com este: não é liberado no Dispose.</summary>
        public IntPtr Keep(IntPtr activate)
        {
            _kept.Add(activate);
            return activate;
        }

        public void Dispose()
        {
            foreach (var candidate in List)
            {
                if (!_kept.Contains(candidate.Activate))
                {
                    Marshal.Release(candidate.Activate);
                }
            }
            List.Clear();
        }

        private void Add(uint flags, bool hardware, ref MFT_REGISTER_TYPE_INFO output)
        {
            if (MFTEnumEx(MFT_CATEGORY_VIDEO_ENCODER, flags, IntPtr.Zero, ref output, out var array, out var count) != 0 || array == IntPtr.Zero)
            {
                return;
            }
            try
            {
                for (var i = 0; i < count; i++)
                {
                    var activate = Marshal.ReadIntPtr(array, i * IntPtr.Size);
                    if (activate == IntPtr.Zero)
                    {
                        continue;
                    }
                    var name = GetString(activate, MFT_FRIENDLY_NAME_Attribute) ?? (hardware ? "placa de vídeo" : "Microsoft");
                    List.Add(new Candidate(activate, name, hardware));
                }
            }
            finally
            {
                Marshal.FreeCoTaskMem(array);
            }
        }
    }
}
