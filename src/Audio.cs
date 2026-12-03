using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace SoundBox
{
    public static class Audio
    {
        // NCM container layout and stream transform adapted from taurusxin/ncmdump (MIT).
        static void Skip(BinaryReader reader, long count)
        {
            Stream stream = reader.BaseStream;
            if (count < 0 || count > stream.Length - stream.Position)
                throw new InvalidDataException("文件头不完整，请重新获取完整的音乐文件。");
            stream.Position += count;
        }

        static byte[] NcmMask(BinaryReader reader)
        {
            if (Encoding.ASCII.GetString(reader.ReadBytes(8)) != "CTENFDAM")
                throw new InvalidDataException("无法识别 NCM 文件头，请确认文件格式。");
            Skip(reader, 2);
            uint length = reader.ReadUInt32();
            if (length == 0 || length > 65536 || length % 16 != 0)
                throw new InvalidDataException("NCM 密钥段长度无效。");
            byte[] block = reader.ReadBytes((int)length);
            if (block.Length != length) throw new EndOfStreamException();
            for (int i = 0; i < block.Length; i++) block[i] ^= 0x64;
            byte[] key;
            using (Aes aes = Aes.Create())
            {
                aes.Mode = CipherMode.ECB;
                aes.Key = Encoding.ASCII.GetBytes("hzHRAmso5kInbaxW");
                using (ICryptoTransform decoder = aes.CreateDecryptor())
                    key = decoder.TransformFinalBlock(block, 0, block.Length);
            }
            const string prefix = "neteasecloudmusic";
            if (key.Length <= prefix.Length || Encoding.ASCII.GetString(key, 0, prefix.Length) != prefix)
                throw new InvalidDataException("无法读取此版本的 NCM 密钥。");

            byte[] box = new byte[256];
            for (int i = 0; i < box.Length; i++) box[i] = (byte)i;
            int last = 0;
            for (int i = 0; i < box.Length; i++)
            {
                byte original = box[i];
                last = (original + last + key[prefix.Length + i % (key.Length - prefix.Length)]) & 255;
                box[i] = box[last];
                box[last] = original;
            }
            byte[] mask = new byte[256];
            for (int i = 0; i < mask.Length; i++)
            {
                int j = (i + 1) & 255;
                mask[i] = box[(box[j] + box[(box[j] + j) & 255]) & 255];
            }
            Skip(reader, reader.ReadUInt32()); // Outer tags
            Skip(reader, 5);                   // CRC and image version
            uint frame = reader.ReadUInt32();
            uint image = reader.ReadUInt32();
            if (image > frame) throw new InvalidDataException("NCM 封面段损坏。");
            Skip(reader, frame);
            return mask;
        }

        static string Identify(byte[] bytes, int n)
        {
            if (n < 12) throw new InvalidDataException("音频数据太短，请确认文件已下载完整。");
            string head = Encoding.ASCII.GetString(bytes, 0, 12);
            if (head.StartsWith("fLaC", StringComparison.Ordinal)) return "flac";
            if (head.Substring(4, 4) == "ftyp") return "m4a";
            if (head.StartsWith("RIFF", StringComparison.Ordinal) && head.Substring(8) == "WAVE") return "wav";
            if (head.StartsWith("OggS", StringComparison.Ordinal)) return "ogg";
            if (bytes[0] == 255 && (bytes[1] & 0xf6) == 0xf0) return "aac";
            if (head.StartsWith("ID3", StringComparison.Ordinal) ||
                (bytes[0] == 255 && (bytes[1] & 0xe6) == 0xe2)) return "mp3";
            throw new InvalidDataException("未识别到支持的音频流，文件可能不完整或采用了其他缓存格式。");
        }

        static string Extract(string source, string temp, CancellationToken token)
        {
            using (var reader = new BinaryReader(File.OpenRead(source)))
            using (var target = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] mask;
                switch (Path.GetExtension(source).ToLowerInvariant())
                {
                    case ".ncm": mask = NcmMask(reader); break;
                    case ".uc": mask = Enumerable.Repeat((byte)0xa3, 256).ToArray(); break;
                    default: throw new InvalidDataException("支持的输入格式为 .ncm 和 .uc。");
                }
                byte[] data = new byte[128 * 1024];
                string format = null;
                int offset = 0, count;
                while ((count = reader.Read(data, 0, data.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    for (int i = 0; i < count; i++) data[i] ^= mask[(offset + i) & 255];
                    offset = (offset + count) & 255;
                    if (format == null) format = Identify(data, count);
                    target.Write(data, 0, count);
                }
                if (format == null) throw new InvalidDataException("文件中没有音频数据。");
                return format;
            }
        }

        static string Encoder(string format)
        {
            switch (format)
            {
                case "flac": return "-c:a flac -compression_level 5";
                case "mp3": return "-c:a libmp3lame -b:a 320k";
                case "wav": return "-c:a pcm_s24le";
                case "alac": return "-c:a alac";
                case "aac": return "-c:a aac -b:a 256k";
                case "opus": return "-c:a libopus -b:a 192k -vbr on";
                default: throw new ArgumentException("未知输出格式。");
            }
        }

        static string FindFfmpeg()
        {
            string[] dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';');
            foreach (var dir in new[] {AppDomain.CurrentDomain.BaseDirectory}.Concat(dirs))
            {
                string value = dir.Trim().Trim('"');
                if (value.Length == 0 || value.IndexOfAny(Path.GetInvalidPathChars()) >= 0) continue;
                string candidate = Path.Combine(value, "ffmpeg.exe");
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }
            throw new FileNotFoundException("转码需要 FFmpeg。请将 ffmpeg.exe 放在应用旁边，或加入 PATH 后重新打开应用。");
        }

        static void Encode(string input, string kind, string output, string format, CancellationToken token)
        {
            string demuxer = kind == "m4a" ? "mov" : kind;
            string args = "-hide_banner -nostdin -v error -xerror -protocol_whitelist file -f " + demuxer +
                " -i \"" + input + "\" -map 0:a:0 -vn " + Encoder(format) + " -n \"" + output + "\"";
            var info = new ProcessStartInfo(FindFfmpeg(), args) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
                StandardErrorEncoding = Encoding.UTF8
            };
            using (var process = Process.Start(info))
            {
                var errors = process.StandardError.ReadToEndAsync();
                while (!process.WaitForExit(120))
                {
                    if (token.IsCancellationRequested)
                    {
                        try { process.Kill(); } catch (InvalidOperationException) { }
                        process.WaitForExit();
                        token.ThrowIfCancellationRequested();
                    }
                }
                string message = errors.Result.Trim();
                if (process.ExitCode != 0)
                    throw new InvalidDataException("FFmpeg 转码失败。" + Environment.NewLine +
                        (message.Length > 1200 ? message.Substring(message.Length - 1200) : message));
            }
        }

        public static string Export(string source, string folder, string format, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            folder = Path.GetFullPath(folder);
            Directory.CreateDirectory(folder);
            string prefix = Path.Combine(folder, ".soundbox-" + Guid.NewGuid().ToString("N"));
            string extracted = prefix + ".part", encoded = null;
            try
            {
                string original = Extract(source, extracted, token);
                string extension = original, ready = extracted;
                if (format != "original" && !(format == original && (format == "mp3" || format == "flac")))
                {
                    extension = format == "alac" || format == "aac" ? "m4a" : format;
                    encoded = prefix + "." + extension;
                    Encode(extracted, original, encoded, format, token);
                    if (new FileInfo(encoded).Length == 0) throw new InvalidDataException("编码器返回了空文件。");
                    ready = encoded;
                }
                string name = Path.GetFileNameWithoutExtension(source);
                for (int index = 1; ; index++)
                {
                    token.ThrowIfCancellationRequested();
                    string suffix = index == 1 ? "" : " (" + index + ")";
                    string result = Path.Combine(folder, name + suffix + "." + extension);
                    try { File.Move(ready, result); return result; }
                    catch (IOException) { if (!File.Exists(result) && !Directory.Exists(result)) throw; }
                }
            }
            finally
            {
                File.Delete(extracted);
                if (encoded != null) File.Delete(encoded);
            }
        }
    }
}
