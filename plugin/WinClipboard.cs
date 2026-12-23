// Gli appunti di Windows letti senza Unity (PasteCode.cs). GUIUtility.systemCopyBuffer legge nel thread del sim: se il programma che ha
// copiato non risponde (chi copia può consegnare il testo solo quando qualcuno lo chiede), Windows tiene fermo chi legge anche 30 secondi.
// Qui invece Sequence non aspetta mai nessuno, e Read si chiama da un altro thread. Niente Unity: si può provare da solo.
using System;
using System.Runtime.InteropServices;

namespace OPTCGTrainer
{
    static class WinClipboard
    {
        const uint UnicodeText = 13;
        const int MaxChars = 64;

        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr mem);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr mem);
        [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr mem);

        /// Un numero che cambia ogni volta che cambiano gli appunti; 0 se Windows non lo dice.
        internal static uint Sequence() => GetClipboardSequenceNumber();

        /// Il testo negli appunti; "" se non c'è o è lungo (interessa solo un codice di 7 caratteri: il resto non si copia nemmeno);
        /// null se un altro programma li sta usando in questo momento (si riprova).
        internal static string Read()
        {
            if (!OpenClipboard(IntPtr.Zero)) return null;
            try
            {
                if (!IsClipboardFormatAvailable(UnicodeText)) return "";
                var data = GetClipboardData(UnicodeText); // qui si aspetta il programma che ha copiato
                if (data == IntPtr.Zero) return "";
                var text = GlobalLock(data);
                if (text == IntPtr.Zero) return "";
                try
                {
                    int max = (int)Math.Min((ulong)GlobalSize(data) / 2, MaxChars + 1), n = 0;
                    while (n < max && Marshal.ReadInt16(text, n * 2) != 0) n++;
                    return n > MaxChars ? "" : Marshal.PtrToStringUni(text, n);
                }
                finally { GlobalUnlock(data); }
            }
            finally { CloseClipboard(); }
        }
    }
}
