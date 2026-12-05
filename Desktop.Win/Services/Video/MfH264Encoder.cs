using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Remotely.Shared.Utilities;
using static Remotely.Desktop.Win.Services.Video.MfInterop;

namespace Remotely.Desktop.Win.Services.Video;

/// <summary>
/// Codificador H.264 pelo Media Foundation do Windows (o mesmo das chamadas de vídeo do Windows).
/// Tenta primeiro o da placa de vídeo (NVIDIA, Intel, AMD) e, se não der, o de software da Microsoft.
/// Entrada BGRA, saída H.264 Annex B com baixa latência e sem quadros B.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class MfH264Encoder : IDisposable
{
    // Categorias, tipos e atributos (mfapi.h / codecapi.h).
    private static readonly Guid MFT_CATEGORY_VIDEO_ENCODER = new("f79eac7d-e545-4387-bdee-d647d7bde42a");
    private static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00AA00389B71");
    private static readonly Guid MFVideoFormat_H264 = new("34363248-0000-0010-8000-00AA00389B71");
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
    private static readonly Guid IID_IMFTransform = new("bf94c121-5b05-4e6f-8000-ba598961414d");

    private const uint MF_VERSION = 0x00020070;
    private const uint MFT_ENUM_FLAG_SYNCMFT = 0x1;
    private const uint MFT_ENUM_FLAG_ASYNCMFT = 0x2;
    private const uint MFT_ENUM_FLAG_HARDWARE = 0x4;
    private const uint MFT_ENUM_FLAG_LOCALMFT = 0x10;
    private const uint MFT_ENUM_FLAG_SORTANDFILTER = 0x40;
    private const uint MFT_MESSAGE_COMMAND_FLUSH = 0;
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
    private const uint eAVEncH264VProfile_Base = 66;
    private const uint eAVEncCommonRateControlMode_LowDelayVBR = 4;

    private static readonly object _startupLock = new();
    private static bool _started;

    private readonly int _bitrate;
    private readonly int _frameRate;
    private readonly bool _allowHardware;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private IMFActivate? _activate;
    private IMFTransform? _transform;
    private IMFMediaEventGenerator? _events;
    private ICodecAPI? _codecApi;
    private bool _async;
    private bool _providesSamples;
    private int _outputBufferSize;
    private int _pendingNeedInput;
    private byte[] _sequenceHeader = [];

    public MfH264Encoder(int width, int height, int bitrate, int frameRate, bool allowHardware = true)
    {
        Width = width;
        Height = height;
        _bitrate = bitrate;
        _frameRate = Math.Clamp(frameRate, 5, 60);
        _allowHardware = allowHardware;
        Open();
    }

    public int Width { get; }
    public int Height { get; }
    public string Name { get; private set; } = string.Empty;
    public bool IsHardware { get; private set; }

    public static bool IsAvailable()
    {
        try
        {
            EnsureStarted();
            using var candidates = new Candidates(true);
            return candidates.List.Count > 0;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        Close();
    }

    /// <summary>Codifica a tela (BGRA) e devolve o H.264 produzido (pode vir vazio).</summary>
    public byte[] Encode(IntPtr bgra, int stride, bool forceKeyFrame, out bool isKeyFrame)
    {
        if (_transform is null)
        {
            throw new ObjectDisposedException(nameof(MfH264Encoder));
        }

        if (forceKeyFrame && !RequestKeyFrame())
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
            Marshal.ReleaseComObject(sample);
        }

        var data = Concat(output);
        isKeyFrame = data.Length > 0 && VideoFrames.IsKeyFrame(data);
        if (isKeyFrame && !VideoFrames.HasParameterSets(data) && _sequenceHeader.Length > 0)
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
        using var candidates = new Candidates(_allowHardware);
        foreach (var (activate, friendly, hardware) in candidates.List)
        {
            try
            {
                Configure(activate, hardware);
                _activate = activate;
                candidates.Keep(activate);
                IsHardware = hardware;
                Name = hardware ? $"H.264 por hardware ({friendly})" : "H.264 por software (Windows)";
                return;
            }
            catch (Exception ex)
            {
                errors.Add($"{friendly}: {ex.Message}");
                Close();
            }
        }
        throw new InvalidOperationException(errors.Count == 0
            ? "Nenhum codificador H.264 encontrado no Windows."
            : "Nenhum codificador H.264 aceitou a tela: " + string.Join("; ", errors));
    }

    private void Configure(IMFActivate activate, bool hardware)
    {
        var iid = IID_IMFTransform;
        Check(activate.ActivateObject(ref iid, out var pointer), "ActivateObject");
        try
        {
            _transform = (IMFTransform)Marshal.GetObjectForIUnknown(pointer);
        }
        finally
        {
            Marshal.Release(pointer);
        }

        if (_transform.GetAttributes(out var attributes) == 0 && attributes is not null)
        {
            var asyncKey = MF_TRANSFORM_ASYNC;
            if (attributes.GetUINT32(ref asyncKey, out var isAsync) == 0 && isAsync == 1)
            {
                var unlock = MF_TRANSFORM_ASYNC_UNLOCK;
                Check(attributes.SetUINT32(ref unlock, 1), "MF_TRANSFORM_ASYNC_UNLOCK");
                _async = true;
            }
            var lowLatency = MF_LOW_LATENCY;
            attributes.SetUINT32(ref lowLatency, 1);
            Marshal.ReleaseComObject(attributes);
        }

        _codecApi = _transform as ICodecAPI;
        if (_codecApi is not null)
        {
            SetCodecValue(CODECAPI_AVLowLatencyMode, true);
            if (!SetCodecValue(CODECAPI_AVEncCommonRateControlMode, eAVEncCommonRateControlMode_LowDelayVBR))
            {
                SetCodecValue(CODECAPI_AVEncCommonRateControlMode, 0u); // CBR
            }
            SetCodecValue(CODECAPI_AVEncMPVDefaultBPictureCount, 0u);
        }

        // Saída antes da entrada (exigência dos codificadores). Perfil Baseline primeiro; se recusar, o padrão dele.
        if (SetOutputType(withProfile: true) != 0)
        {
            Check(SetOutputType(withProfile: false), "SetOutputType");
        }
        Check(SetInputType(), "SetInputType (NV12)");

        if (_async)
        {
            _events = (IMFMediaEventGenerator)_transform;
        }

        Check(_transform.GetOutputStreamInfo(0, out var info), "GetOutputStreamInfo");
        _providesSamples = (info.dwFlags & (MFT_OUTPUT_STREAM_PROVIDES_SAMPLES | MFT_OUTPUT_STREAM_CAN_PROVIDE_SAMPLES)) != 0;
        _outputBufferSize = (int)Math.Max(info.cbSize, (uint)(Width * Height * 2));
        ReadSequenceHeader();

        Check(_transform.ProcessMessage(MFT_MESSAGE_COMMAND_FLUSH, IntPtr.Zero), "Flush");
        Check(_transform.ProcessMessage(MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, IntPtr.Zero), "BeginStreaming");
        Check(_transform.ProcessMessage(MFT_MESSAGE_NOTIFY_START_OF_STREAM, IntPtr.Zero), "StartOfStream");
        _pendingNeedInput = 0;
    }

    private int SetOutputType(bool withProfile)
    {
        Check(MFCreateMediaType(out var type), "MFCreateMediaType");
        try
        {
            SetGuid(type, MF_MT_MAJOR_TYPE, MFMediaType_Video);
            SetGuid(type, MF_MT_SUBTYPE, MFVideoFormat_H264);
            SetUInt64(type, MF_MT_FRAME_SIZE, ((ulong)Width << 32) | (uint)Height);
            SetUInt64(type, MF_MT_FRAME_RATE, ((ulong)_frameRate << 32) | 1);
            SetUInt64(type, MF_MT_PIXEL_ASPECT_RATIO, (1UL << 32) | 1);
            SetUInt32(type, MF_MT_INTERLACE_MODE, 2);
            SetUInt32(type, MF_MT_AVG_BITRATE, (uint)_bitrate);
            SetUInt32(type, MF_MT_MAX_KEYFRAME_SPACING, (uint)(_frameRate * 10));
            if (withProfile)
            {
                SetUInt32(type, MF_MT_MPEG2_PROFILE, eAVEncH264VProfile_Base);
            }
            return _transform!.SetOutputType(0, type, 0);
        }
        finally
        {
            Marshal.ReleaseComObject(type);
        }
    }

    private int SetInputType()
    {
        Check(MFCreateMediaType(out var type), "MFCreateMediaType");
        try
        {
            SetGuid(type, MF_MT_MAJOR_TYPE, MFMediaType_Video);
            SetGuid(type, MF_MT_SUBTYPE, MFVideoFormat_NV12);
            SetUInt64(type, MF_MT_FRAME_SIZE, ((ulong)Width << 32) | (uint)Height);
            SetUInt64(type, MF_MT_FRAME_RATE, ((ulong)_frameRate << 32) | 1);
            SetUInt64(type, MF_MT_PIXEL_ASPECT_RATIO, (1UL << 32) | 1);
            SetUInt32(type, MF_MT_INTERLACE_MODE, 2);
            SetUInt32(type, MF_MT_DEFAULT_STRIDE, (uint)Width);
            var hr = _transform!.SetInputType(0, type, 0);
            if (hr == 0)
            {
                return 0;
            }
        }
        finally
        {
            Marshal.ReleaseComObject(type);
        }

        // Alguns codificadores só aceitam um dos tipos que eles mesmos oferecem: procura o NV12 da lista.
        for (uint index = 0; index < 64; index++)
        {
            if (_transform!.GetInputAvailableType(0, index, out var available) != 0 || available is null)
            {
                break;
            }
            try
            {
                var subtypeKey = MF_MT_SUBTYPE;
                if (available.GetGUID(ref subtypeKey, out var subtype) == 0 && subtype == MFVideoFormat_NV12)
                {
                    SetUInt64(available, MF_MT_FRAME_SIZE, ((ulong)Width << 32) | (uint)Height);
                    SetUInt64(available, MF_MT_FRAME_RATE, ((ulong)_frameRate << 32) | 1);
                    return _transform.SetInputType(0, available, 0);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(available);
            }
        }
        return unchecked((int)0xC00D36B4); // MF_E_INVALIDMEDIATYPE
    }

    private void ReadSequenceHeader()
    {
        _sequenceHeader = [];
        if (_transform!.GetOutputCurrentType(0, out var type) != 0 || type is null)
        {
            return;
        }
        try
        {
            var key = MF_MT_MPEG_SEQUENCE_HEADER;
            if (type.GetBlobSize(ref key, out var size) == 0 && size > 0 && size < 4096)
            {
                var blob = new byte[size];
                if (type.GetBlob(ref key, blob, size, out var written) == 0)
                {
                    _sequenceHeader = blob[..(int)written];
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(type);
        }
    }

    private bool RequestKeyFrame() => _codecApi is not null && SetCodecValue(CODECAPI_AVEncVideoForceKeyFrame, 1u);

    private bool SetCodecValue(Guid api, object value)
    {
        try
        {
            var key = api;
            var boxed = value;
            return _codecApi!.SetValue(ref key, ref boxed) == 0;
        }
        catch
        {
            return false;
        }
    }

    private unsafe IMFSample CreateInputSample(IntPtr bgra, int stride)
    {
        var size = Width * Height * 3 / 2;
        Check(MFCreateMemoryBuffer((uint)size, out var buffer), "MFCreateMemoryBuffer");
        try
        {
            Check(buffer.Lock(out var pointer, out _, out _), "Lock");
            try
            {
                var source = new ReadOnlySpan<byte>((void*)bgra, stride * Height);
                var target = new Span<byte>((void*)pointer, size);
                VideoFrames.BgraToNv12(source, stride, Width, Height, target);
            }
            finally
            {
                buffer.Unlock();
            }
            Check(buffer.SetCurrentLength((uint)size), "SetCurrentLength");

            Check(MFCreateSample(out var sample), "MFCreateSample");
            Check(sample.AddBuffer(buffer), "AddBuffer");
            sample.SetSampleTime(_clock.Elapsed.Ticks);
            sample.SetSampleDuration(TimeSpan.TicksPerSecond / _frameRate);
            return sample;
        }
        finally
        {
            Marshal.ReleaseComObject(buffer);
        }
    }

    private void EncodeSync(IMFSample sample, List<byte[]> output)
    {
        var hr = _transform!.ProcessInput(0, sample, 0);
        if (hr == MF_E_NOTACCEPTING)
        {
            DrainSync(output);
            hr = _transform.ProcessInput(0, sample, 0);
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
    private void EncodeAsync(IMFSample sample, List<byte[]> output)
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
        Check(_transform!.ProcessInput(0, sample, 0), "ProcessInput");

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
            var hr = _events!.GetEvent(MF_EVENT_FLAG_NO_WAIT, out var mediaEvent);
            if (hr == MF_E_NO_EVENTS_AVAILABLE || mediaEvent is null)
            {
                return handled;
            }
            Check(hr, "GetEvent");
            try
            {
                mediaEvent.GetEventType(out var type);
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
                Marshal.ReleaseComObject(mediaEvent);
            }
        }
    }

    private int ProcessOutput(List<byte[]> output)
    {
        IMFSample? ownSample = null;
        var buffers = new MFT_OUTPUT_DATA_BUFFER[1];
        if (!_providesSamples)
        {
            Check(MFCreateSample(out ownSample), "MFCreateSample");
            Check(MFCreateMemoryBuffer((uint)_outputBufferSize, out var buffer), "MFCreateMemoryBuffer");
            ownSample.AddBuffer(buffer);
            Marshal.ReleaseComObject(buffer);
            buffers[0].pSample = Marshal.GetIUnknownForObject(ownSample);
        }

        try
        {
            var hr = _transform!.ProcessOutput(0, 1, buffers, out _);
            if (hr == MF_E_TRANSFORM_STREAM_CHANGE)
            {
                // O codificador mudou o formato de saída (ex.: definiu o nível): aceita o novo e segue.
                if (_transform.GetOutputAvailableType(0, 0, out var type) == 0 && type is not null)
                {
                    _transform.SetOutputType(0, type, 0);
                    Marshal.ReleaseComObject(type);
                }
                ReadSequenceHeader();
                return 0;
            }
            if (hr != 0)
            {
                return hr;
            }

            if (buffers[0].pSample != IntPtr.Zero)
            {
                var sample = ownSample ?? (IMFSample)Marshal.GetObjectForIUnknown(buffers[0].pSample);
                try
                {
                    output.Add(ReadSample(sample));
                }
                finally
                {
                    if (ownSample is null)
                    {
                        Marshal.ReleaseComObject(sample);
                    }
                }
            }
            return 0;
        }
        finally
        {
            if (buffers[0].pSample != IntPtr.Zero)
            {
                Marshal.Release(buffers[0].pSample);
            }
            if (buffers[0].pEvents != IntPtr.Zero)
            {
                Marshal.Release(buffers[0].pEvents);
            }
            if (ownSample is not null)
            {
                Marshal.ReleaseComObject(ownSample);
            }
        }
    }

    private static byte[] ReadSample(IMFSample sample)
    {
        Check(sample.ConvertToContiguousBuffer(out var buffer), "ConvertToContiguousBuffer");
        try
        {
            Check(buffer.Lock(out var pointer, out _, out var length), "Lock");
            try
            {
                var data = new byte[length];
                Marshal.Copy(pointer, data, 0, (int)length);
                return data;
            }
            finally
            {
                buffer.Unlock();
            }
        }
        finally
        {
            Marshal.ReleaseComObject(buffer);
        }
    }

    private void Close()
    {
        try
        {
            _transform?.ProcessMessage(MFT_MESSAGE_NOTIFY_END_STREAMING, IntPtr.Zero);
        }
        catch
        {
            // Já fechado.
        }
        try
        {
            _activate?.ShutdownObject();
        }
        catch
        {
        }
        ReleaseIfComObject(_transform);
        ReleaseIfComObject(_activate);
        _transform = null;
        _events = null;
        _codecApi = null;
        _activate = null;
        _async = false;
    }

    private static void ReleaseIfComObject(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
        {
            try
            {
                Marshal.FinalReleaseComObject(value);
            }
            catch
            {
            }
        }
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

    private static void SetGuid(IMFMediaType type, Guid key, Guid value) => Check(type.SetGUID(ref key, ref value), "SetGUID");

    private static void SetUInt32(IMFMediaType type, Guid key, uint value) => Check(type.SetUINT32(ref key, value), "SetUINT32");

    private static void SetUInt64(IMFMediaType type, Guid key, ulong value) => Check(type.SetUINT64(ref key, value), "SetUINT64");

    private static void Check(int hr, string what)
    {
        if (hr < 0)
        {
            throw new COMException($"{what} falhou (0x{hr:X8})", hr);
        }
    }

    /// <summary>Codificadores H.264 instalados, na ordem de preferência (placa de vídeo primeiro).</summary>
    private sealed class Candidates : IDisposable
    {
        private readonly HashSet<IMFActivate> _kept = [];

        public Candidates(bool allowHardware)
        {
            var output = new MFT_REGISTER_TYPE_INFO { guidMajorType = MFMediaType_Video, guidSubtype = MFVideoFormat_H264 };
            if (allowHardware)
            {
                Add(MFT_ENUM_FLAG_HARDWARE | MFT_ENUM_FLAG_ASYNCMFT | MFT_ENUM_FLAG_SORTANDFILTER, true, ref output);
            }
            Add(MFT_ENUM_FLAG_SYNCMFT | MFT_ENUM_FLAG_LOCALMFT | MFT_ENUM_FLAG_SORTANDFILTER, false, ref output);
        }

        public List<(IMFActivate Activate, string Name, bool Hardware)> List { get; } = [];

        public void Keep(IMFActivate activate) => _kept.Add(activate);

        public void Dispose()
        {
            foreach (var (activate, _, _) in List)
            {
                if (!_kept.Contains(activate))
                {
                    ReleaseIfComObject(activate);
                }
            }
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
                    var pointer = Marshal.ReadIntPtr(array, i * IntPtr.Size);
                    if (pointer == IntPtr.Zero)
                    {
                        continue;
                    }
                    var activate = (IMFActivate)Marshal.GetObjectForIUnknown(pointer);
                    Marshal.Release(pointer);
                    List.Add((activate, FriendlyName(activate) ?? (hardware ? "placa de vídeo" : "Microsoft"), hardware));
                }
            }
            finally
            {
                Marshal.FreeCoTaskMem(array);
            }
        }

        private static string? FriendlyName(IMFActivate activate)
        {
            var key = MFT_FRIENDLY_NAME_Attribute;
            if (activate.GetAllocatedString(ref key, out var pointer, out _) != 0 || pointer == IntPtr.Zero)
            {
                return null;
            }
            try
            {
                return Marshal.PtrToStringUni(pointer);
            }
            finally
            {
                Marshal.FreeCoTaskMem(pointer);
            }
        }
    }
}
