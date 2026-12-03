using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;

namespace LoRModLoadingProgress.Installer
{
    internal static class PayloadArchive
    {
        private const string Magic = "LORMLP01";
        private const int FooterLength = 16;

        internal static string Extract()
        {
            string executable = Assembly.GetExecutingAssembly().Location;
            byte[] payload;
            using (FileStream stream = File.Open(executable, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length <= FooterLength) throw new InvalidDataException("安装器中没有附加载荷。");
                stream.Seek(-FooterLength, SeekOrigin.End);
                byte[] magic = ReadExactly(stream, 8);
                if (Encoding.ASCII.GetString(magic) != Magic) throw new InvalidDataException("安装器载荷标记无效。");
                long payloadLength = BitConverter.ToInt64(ReadExactly(stream, 8), 0);
                if (payloadLength <= 0 || payloadLength > stream.Length - FooterLength || payloadLength > int.MaxValue)
                    throw new InvalidDataException("安装器载荷长度无效。");
                stream.Seek(-(FooterLength + payloadLength), SeekOrigin.End);
                payload = ReadExactly(stream, (int)payloadLength);
            }

            string root = Path.Combine(Path.GetTempPath(), "LoRModLoadingProgressInstaller", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            string rootPrefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            try
            {
                using (MemoryStream memory = new MemoryStream(payload, false))
                using (ZipArchive archive = new ZipArchive(memory, ZipArchiveMode.Read))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        string destination = Path.GetFullPath(Path.Combine(root, entry.FullName));
                        if (!destination.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("安装器载荷包含不安全路径。");
                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            Directory.CreateDirectory(destination);
                            continue;
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(destination));
                        using (Stream input = entry.Open())
                        using (FileStream output = File.Create(destination)) input.CopyTo(output);
                    }
                }
                return root;
            }
            catch
            {
                try { Directory.Delete(root, true); } catch { }
                throw;
            }
        }

        private static byte[] ReadExactly(Stream stream, int count)
        {
            byte[] buffer = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                int read = stream.Read(buffer, offset, count - offset);
                if (read <= 0) throw new EndOfStreamException();
                offset += read;
            }
            return buffer;
        }
    }
}
