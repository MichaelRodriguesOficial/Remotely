using System.Runtime.InteropServices;

namespace Monitaris.Desktop.Win.Services.Video;

/// <summary>
/// Chamadas COM do Media Foundation feitas direto pela tabela de métodos (vtable), sem os
/// envoltórios de COM do .NET. Os envoltórios tentavam gerar uma "type library" para as
/// interfaces do Media Foundation e falhavam com 0x80131165 no codificador da Intel.
/// Cada número abaixo é a posição do método na interface (0, 1 e 2 são do IUnknown).
/// </summary>
internal static unsafe class MfInterop
{
    // IMFAttributes (base de IMFMediaType, IMFSample, IMFActivate e IMFMediaEvent)
    public const int Attr_GetUINT32 = 7;
    public const int Attr_GetGUID = 10;
    public const int Attr_GetAllocatedString = 13;
    public const int Attr_GetBlobSize = 14;
    public const int Attr_GetBlob = 15;
    public const int Attr_SetUINT32 = 21;
    public const int Attr_SetUINT64 = 22;
    public const int Attr_SetGUID = 24;

    // IMFSample
    public const int Sample_SetSampleTime = 36;
    public const int Sample_SetSampleDuration = 38;
    public const int Sample_ConvertToContiguousBuffer = 41;
    public const int Sample_AddBuffer = 42;

    // IMFMediaBuffer
    public const int Buffer_Lock = 3;
    public const int Buffer_Unlock = 4;
    public const int Buffer_SetCurrentLength = 6;

    // IMFActivate
    public const int Activate_ActivateObject = 33;
    public const int Activate_ShutdownObject = 34;

    // IMFMediaEvent
    public const int Event_GetType = 33;

    // IMFMediaEventGenerator
    public const int EventGen_GetEvent = 3;

    // IMFTransform
    public const int Transform_GetOutputStreamInfo = 7;
    public const int Transform_GetAttributes = 8;
    public const int Transform_GetInputAvailableType = 13;
    public const int Transform_GetOutputAvailableType = 14;
    public const int Transform_SetInputType = 15;
    public const int Transform_SetOutputType = 16;
    public const int Transform_GetOutputCurrentType = 18;
    public const int Transform_ProcessMessage = 23;
    public const int Transform_ProcessInput = 24;
    public const int Transform_ProcessOutput = 25;

    // ICodecAPI
    public const int CodecApi_SetValue = 9;

    public static readonly Guid IID_IMFTransform = new("bf94c121-5b05-4e6f-8000-ba598961414d");
    public static readonly Guid IID_IMFMediaEventGenerator = new("2CD0BD52-BCD5-4B89-B62C-EADC0C031E7D");
    public static readonly Guid IID_ICodecAPI = new("901db4c7-31ce-41a2-85dc-8fa0bf41b8da");

    [StructLayout(LayoutKind.Sequential)]
    public struct MFT_OUTPUT_STREAM_INFO
    {
        public uint dwFlags;
        public uint cbSize;
        public uint cbAlignment;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MFT_OUTPUT_DATA_BUFFER
    {
        public uint dwStreamID;
        public IntPtr pSample;
        public uint dwStatus;
        public IntPtr pEvents;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MFT_REGISTER_TYPE_INFO
    {
        public Guid guidMajorType;
        public Guid guidSubtype;
    }

    /// <summary>VARIANT (só os tipos usados: VT_UI4 e VT_BOOL). 24 bytes no x64, 16 no x86.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    public struct VARIANT
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public uint ulVal;
        [FieldOffset(8)] public short boolVal;

        public static VARIANT UInt32(uint value) => new() { vt = 19, ulVal = value };
        public static VARIANT Bool(bool value) => new() { vt = 11, boolVal = (short)(value ? -1 : 0) };
    }

    [DllImport("mfplat.dll", ExactSpelling = true)]
    public static extern int MFStartup(uint version, uint flags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    public static extern int MFTEnumEx(Guid category, uint flags, IntPtr inputType, ref MFT_REGISTER_TYPE_INFO outputType, out IntPtr activates, out uint count);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    public static extern int MFCreateMediaType(out IntPtr mediaType);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    public static extern int MFCreateSample(out IntPtr sample);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    public static extern int MFCreateMemoryBuffer(uint maxLength, out IntPtr buffer);

    private static void* Slot(IntPtr instance, int index) => (*(void***)instance)[index];

    // Assinaturas usadas (o primeiro parâmetro é sempre o próprio objeto).
    public static int Call(IntPtr p, int slot) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(p, slot))(p);

    public static int Call(IntPtr p, int slot, uint a) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Slot(p, slot))(p, a);

    public static int Call(IntPtr p, int slot, long a) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Slot(p, slot))(p, a);

    public static int Call(IntPtr p, int slot, IntPtr a) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Slot(p, slot))(p, a);

    public static int Call(IntPtr p, int slot, uint a, IntPtr b) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, int>)Slot(p, slot))(p, a, b);

    public static int Call(IntPtr p, int slot, uint a, IntPtr b, uint c) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, uint, int>)Slot(p, slot))(p, a, b, c);

    public static int Call(IntPtr p, int slot, uint a, uint b, IntPtr c) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr, int>)Slot(p, slot))(p, a, b, c);

    public static int Call(IntPtr p, int slot, uint a, uint b, IntPtr c, IntPtr d) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr, IntPtr, int>)Slot(p, slot))(p, a, b, c, d);

    public static int Call(IntPtr p, int slot, IntPtr a, IntPtr b) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, int>)Slot(p, slot))(p, a, b);

    public static int Call(IntPtr p, int slot, IntPtr a, IntPtr b, IntPtr c) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr, int>)Slot(p, slot))(p, a, b, c);

    public static int Call(IntPtr p, int slot, IntPtr a, IntPtr b, uint c, IntPtr d) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, uint, IntPtr, int>)Slot(p, slot))(p, a, b, c, d);

    public static int Call(IntPtr p, int slot, IntPtr a, uint b) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int>)Slot(p, slot))(p, a, b);

    public static int Call(IntPtr p, int slot, IntPtr a, ulong b) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, ulong, int>)Slot(p, slot))(p, a, b);

    // Atalhos de IMFAttributes (a chave vai por ponteiro).
    public static int SetUInt32(IntPtr attributes, Guid key, uint value) => Call(attributes, Attr_SetUINT32, (IntPtr)(&key), value);
    public static int SetUInt64(IntPtr attributes, Guid key, ulong value) => Call(attributes, Attr_SetUINT64, (IntPtr)(&key), value);
    public static int SetGuid(IntPtr attributes, Guid key, Guid value) => Call(attributes, Attr_SetGUID, (IntPtr)(&key), (IntPtr)(&value));

    public static int GetUInt32(IntPtr attributes, Guid key, out uint value)
    {
        uint result = 0;
        var hr = Call(attributes, Attr_GetUINT32, (IntPtr)(&key), (IntPtr)(&result));
        value = result;
        return hr;
    }

    public static int GetGuid(IntPtr attributes, Guid key, out Guid value)
    {
        Guid result = default;
        var hr = Call(attributes, Attr_GetGUID, (IntPtr)(&key), (IntPtr)(&result));
        value = result;
        return hr;
    }

    public static string? GetString(IntPtr attributes, Guid key)
    {
        IntPtr text = IntPtr.Zero;
        uint length = 0;
        if (Call(attributes, Attr_GetAllocatedString, (IntPtr)(&key), (IntPtr)(&text), (IntPtr)(&length)) != 0 || text == IntPtr.Zero)
        {
            return null;
        }
        try
        {
            return Marshal.PtrToStringUni(text);
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }
    }

    public static byte[] GetBlob(IntPtr attributes, Guid key)
    {
        uint size = 0;
        if (Call(attributes, Attr_GetBlobSize, (IntPtr)(&key), (IntPtr)(&size)) != 0 || size == 0 || size > 4096)
        {
            return [];
        }
        var blob = new byte[size];
        uint written = 0;
        fixed (byte* pointer = blob)
        {
            if (Call(attributes, Attr_GetBlob, (IntPtr)(&key), (IntPtr)pointer, size, (IntPtr)(&written)) != 0)
            {
                return [];
            }
        }
        return blob[..(int)written];
    }

    public static IntPtr QueryInterface(IntPtr instance, Guid iid)
    {
        return Marshal.QueryInterface(instance, in iid, out var result) == 0 ? result : IntPtr.Zero;
    }

    public static void Release(ref IntPtr pointer)
    {
        if (pointer != IntPtr.Zero)
        {
            Marshal.Release(pointer);
            pointer = IntPtr.Zero;
        }
    }
}
