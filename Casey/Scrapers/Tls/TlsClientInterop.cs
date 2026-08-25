using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Casey.Scrapers.Tls
{
    // Raw P/Invoke surface for bogdanfinn/tls-client.
    internal static class TlsClientInterop
    {
        private const string Library = "tls-client-64.dll";

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "request")]
        private static extern IntPtr Request(byte[] payload);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "freeMemory")]
        private static extern void FreeMemory(byte[] responseId);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "destroySession")]
        private static extern IntPtr DestroySession(byte[] payload);

        // Sends one request and returns the parsed response, freeing the Go-side buffer.
        public static JsonElement Send(object payload)
        {
            IntPtr pointer;
            try
            {
                pointer = Request(ToCString(JsonSerializer.SerializeToUtf8Bytes(payload)));
            }
            catch (DllNotFoundException ex)
            {
                throw new TlsClientException(
                    $"Could not load {Library}. It must sit next to the built executable — check that " +
                    "lib/tls-client-64.dll is present and that the build copied it to the output directory. " +
                    "The library is Windows x64 only.", ex);
            }

            if (pointer == IntPtr.Zero)
            {
                throw new TlsClientException("tls-client returned a null pointer.");
            }

            var json = Marshal.PtrToStringUTF8(pointer)
                ?? throw new TlsClientException("tls-client returned an empty response.");

            using var document = JsonDocument.Parse(json);
            var response = document.RootElement.Clone();

            if (response.TryGetProperty("id", out var id) && id.GetString() is { } responseId)
            {
                FreeMemory(ToCString(Encoding.UTF8.GetBytes(responseId)));
            }

            return response;
        }

        public static void CloseSession(string sessionId)
        {
            DestroySession(ToCString(JsonSerializer.SerializeToUtf8Bytes(new { sessionId })));
        }

        private static byte[] ToCString(byte[] utf8)
        {
            var buffer = new byte[utf8.Length + 1];
            Array.Copy(utf8, buffer, utf8.Length);
            return buffer;
        }
    }

    public sealed class TlsClientException : Exception
    {
        public TlsClientException(string message) : base(message)
        {
        }

        public TlsClientException(string message, Exception innerException) : base(message, innerException)
        {
        }
    }
}
