using System;
using System.Runtime.InteropServices;

/// <summary>
/// Vosk（libvosk）の呼び出し口。Windows x64 用の DLL を使う。
/// </summary>
public static class VoskNative
{
    private const string NativeLibrary = "libvosk";

    [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern void vosk_set_log_level(int logLevel);

    [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr vosk_model_new([MarshalAs(UnmanagedType.LPUTF8Str)] string path);

    [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern void vosk_model_free(IntPtr model);

    [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int vosk_model_find_word(IntPtr model, [MarshalAs(UnmanagedType.LPUTF8Str)] string word);

    [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr vosk_recognizer_new_grm(IntPtr model, float sampleRate,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string grammar);

    [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern void vosk_recognizer_set_words(IntPtr recognizer, int words);

    [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int vosk_recognizer_accept_waveform_s(IntPtr recognizer, [In] short[] data, int length);

    [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr vosk_recognizer_final_result(IntPtr recognizer);

    [DllImport(NativeLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern void vosk_recognizer_free(IntPtr recognizer);
}
