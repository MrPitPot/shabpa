using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
namespace Shabpa.Core;

public static partial class ConnectionDiagnostics
{
    internal static string? Host(string raw)
    {
        try
        {
            string host = new IdnMapping().GetAscii(raw.Trim().TrimEnd('.'));
            if (host.Length == 0 || host.Length > 253 || IPAddress.TryParse(host, out _))
            {
                return null;
            }
            return (host.Split('.').All(delegate(string l)
            {
                int length = l.Length;
                if (length > 0 && length <= 63 && l[0] != '-')
                {
                    if (l[l.Length - 1] != '-')
                    {
                        return l.All((char c) => char.IsAsciiLetterOrDigit(c) || c == '-');
                    }
                }
                return false;
            }) && host.Contains('.')) ? host : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    internal static byte[] Question(string host, ushort id)
    {
        using MemoryStream buffer = new MemoryStream();
        buffer.Write(new byte[] { (byte)(id >> 8), (byte)id, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 });
        string[] array = host.Split('.');
        foreach (string label in array)
        {
            buffer.WriteByte((byte)label.Length);
            buffer.Write(Encoding.ASCII.GetBytes(label));
        }
        buffer.Write(new byte[5] { 0, 0, 1, 0, 1 });
        return buffer.ToArray();
    }

    internal static int? ResponseCode(ReadOnlySpan<byte> b, ushort id)
    {
        if (b.Length < 12 || b[0] != (byte)(id >> 8) || b[1] != (byte)id || (b[2] & 0x80) == 0 || (b[2] & 0x78) != 0)
        {
            return null;
        }
        return b[3] & 0xF;
    }
}
