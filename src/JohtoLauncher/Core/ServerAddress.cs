using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace JohtoLauncher.Core
{
    public sealed class ServerAddress
    {
        public const string Default = "127.0.0.1:25565";
        public const int DefaultPort = 25565;

        public ServerAddress(string host, int port)
        {
            Host = host;
            Port = port;
        }

        public string Host { get; }
        public int Port { get; }

        public override string ToString() =>
            (Host.Contains(":") ? "[" + Host + "]" : Host) + ":" + Port.ToString(CultureInfo.InvariantCulture);

        private static readonly Regex HostName = new Regex(@"^(?=.{1,253}$)[A-Za-z0-9]([A-Za-z0-9\-]{0,61}[A-Za-z0-9])?(\.[A-Za-z0-9]([A-Za-z0-9\-]{0,61}[A-Za-z0-9])?)*$");

        public static bool TryParse(string text, out ServerAddress address, out string error)
        {
            address = null;
            error = null;
            text = (text ?? "").Trim();
            if (text.Length == 0) { error = "Escribe una dirección, por ejemplo 192.168.1.20:25565."; return false; }

            string host = text, portText = null;
            if (text.StartsWith("["))
            {
                var end = text.IndexOf(']');
                if (end < 0) { error = "Falta el corchete de cierre en la dirección IPv6."; return false; }
                host = text.Substring(1, end - 1);
                var rest = text.Substring(end + 1);
                if (rest.StartsWith(":")) portText = rest.Substring(1);
                else if (rest.Length > 0) { error = "Formato no válido tras la dirección IPv6."; return false; }
            }
            else
            {
                var colons = text.Split(':').Length - 1;
                if (colons == 1)
                {
                    var i = text.LastIndexOf(':');
                    host = text.Substring(0, i);
                    portText = text.Substring(i + 1);
                }
                else if (colons > 1) { error = "Para IPv6 usa corchetes, por ejemplo [::1]:25565."; return false; }
            }

            var port = DefaultPort;
            if (portText != null &&
                (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535))
            {
                error = "El puerto debe ser un número entre 1 y 65535.";
                return false;
            }

            var isIp = System.Net.IPAddress.TryParse(host, out _);
            if (!isIp && !HostName.IsMatch(host))
            {
                error = "La dirección contiene caracteres no válidos.";
                return false;
            }
            address = new ServerAddress(host, port);
            return true;
        }

        public static string Normalize(string text) =>
            TryParse(text, out var a, out _) ? a.ToString() : null;
    }
}
