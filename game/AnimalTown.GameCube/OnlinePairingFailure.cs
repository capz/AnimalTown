using System;
using System.IO;

// Exact SDK 392 I/O constants only. Unknown text, nested exceptions and request
// data never become diagnostic output. Keep the existing LINK FAILED marker.
internal static class OnlinePairingFailure
{
    internal static string Describe(Exception error)=>"ANIMALTOWN ONLINE LINK FAILURE code "+Code(error);
    private static int Code(Exception error)
    {
        if(error is not IOException)return 0;
        string message=error.Message;
        if(message=="TLS unavailable or not securely configured.")return 1;
        if(message=="TLS handshake or certificate verification failed.")return 2;
        if(message=="HTTP write closed.")return 3;
        if(message=="HTTP headers truncated.")return 4;
        if(message=="HTTP headers exceed limit.")return 5;
        if(message=="HTTP body exceeds buffer limit; use streaming.")return 6;
        if(message=="HTTP streamed body exceeds limit.")return 7;
        if(message=="HTTP response body truncated.")return 8;
        return 0;
    }
}
