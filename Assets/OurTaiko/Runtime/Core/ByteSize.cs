using System.Globalization;

namespace OurTaiko
{
    /// <summary>A size of files as the game writes it: KB, MB from 1 MB on and GB from 1 GB on, each 1024 of the last.</summary>
    public static class ByteSize
    {
        const double Kilo = 1024, Mega = Kilo * 1024, Giga = Mega * 1024;

        public static string Text(long bytes)
        {
            string Number(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);
            return bytes >= Giga ? Number(bytes / Giga, "0.00") + " GB" : bytes >= Mega ? Number(bytes / Mega, "0.0") + " MB" : Number(bytes / Kilo, "0") + " KB";
        }
    }
}
