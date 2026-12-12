using System.Buffers.Binary;
using System.Text;

namespace DoLLauncher.Services;

/// <summary>
/// 读取 ModLoader 原生 .modpack 容器里的 boot.json。
/// 容器结构：64 字节魔数块 + 3 个 int64 偏移（ModMeta 起止、文件数据起点）+ BSON(ModMeta) + 文件数据块。
/// ModMeta 中的 bootJsonFile 给出块索引 b 与字节长度 l，实际文件位于 数据起点 + b * blockSize。
/// 这里只读取元数据，不解析、不解密文件内容；带 cryptoInfo 的加密包无法在无密码时读取。
/// </summary>
internal static class ModPackBootReader
{
    private static readonly byte[] Magic = "JeremieModLoader"u8.ToArray();
    private const int MagicBlock = 64;

    public static bool TryReadBootJson(string path, out string bootJson)
    {
        bootJson = "";
        try
        {
            using var fs = File.OpenRead(path);
            if (fs.Length < MagicBlock + 24) return false;

            var header = new byte[MagicBlock + 24];
            fs.ReadExactly(header, 0, header.Length);
            if (!header.AsSpan(0, Magic.Length).SequenceEqual(Magic)) return false;

            var metaStart = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(MagicBlock));
            var metaEnd = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(MagicBlock + 8));
            var fileStart = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(MagicBlock + 16));
            if (metaStart < header.Length || metaEnd <= metaStart || metaEnd > fs.Length) return false;
            if (metaEnd - metaStart > 8 * 1024 * 1024) return false;
            if (fileStart < metaEnd || fileStart > fs.Length) return false;

            var metaBuffer = new byte[metaEnd - metaStart];
            fs.Position = metaStart;
            fs.ReadExactly(metaBuffer, 0, metaBuffer.Length);

            var meta = BsonLite.Parse(metaBuffer);
            if (meta.ContainsKey("cryptoInfo")) return false;
            if (!meta.TryGetValue("blockSize", out var blockSizeValue)) return false;
            if (!meta.TryGetValue("bootJsonFile", out var bootFileValue)) return false;
            if (bootFileValue is not Dictionary<string, object?> bootFile) return false;

            var blockSize = Convert.ToInt64(blockSizeValue);
            if (blockSize <= 0 || blockSize > 1024 * 1024 * 64) return false;
            if (!bootFile.TryGetValue("b", out var beginValue) ||
                !bootFile.TryGetValue("l", out var lengthValue)) return false;

            var begin = Convert.ToInt64(beginValue);
            var length = Convert.ToInt64(lengthValue);
            if (begin < 0 || length <= 0 || length > 4 * 1024 * 1024) return false;

            var position = fileStart + begin * blockSize;
            if (position < 0 || position + length > fs.Length) return false;

            var buffer = new byte[length];
            fs.Position = position;
            fs.ReadExactly(buffer, 0, buffer.Length);
            bootJson = Encoding.UTF8.GetString(buffer);
            return bootJson.TrimStart().StartsWith('{');
        }
        catch
        {
            return false;
        }
    }

    /// <summary>只覆盖 .modpack 需要的 BSON 类型，未知类型会让整次解析失败并回退到按文件名展示。</summary>
    private static class BsonLite
    {
        public static Dictionary<string, object?> Parse(ReadOnlySpan<byte> data)
        {
            var offset = 0;
            return ReadDocument(data, ref offset);
        }

        private static Dictionary<string, object?> ReadDocument(ReadOnlySpan<byte> data, ref int offset)
        {
            if (offset + 4 > data.Length) throw new InvalidDataException("BSON 文档过短");
            var start = offset;
            var size = BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
            var end = start + size;
            if (size < 5 || end > data.Length) throw new InvalidDataException("BSON 文档长度非法");

            offset += 4;
            var document = new Dictionary<string, object?>(StringComparer.Ordinal);
            while (offset < end - 1)
            {
                var type = data[offset++];
                if (type == 0) break;

                var nameLength = data[offset..].IndexOf((byte)0);
                if (nameLength < 0) throw new InvalidDataException("BSON 字段名未结束");
                var name = Encoding.UTF8.GetString(data.Slice(offset, nameLength));
                offset += nameLength + 1;

                document[name] = ReadValue(data, ref offset, type);
            }

            offset = end;
            return document;
        }

        private static object? ReadValue(ReadOnlySpan<byte> data, ref int offset, byte type)
        {
            switch (type)
            {
                case 0x01:
                {
                    var value = BinaryPrimitives.ReadDoubleLittleEndian(data[offset..]);
                    offset += 8;
                    return value;
                }
                case 0x02:
                {
                    var length = BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
                    offset += 4;
                    var text = Encoding.UTF8.GetString(data.Slice(offset, length - 1));
                    offset += length;
                    return text;
                }
                case 0x03:
                    return ReadDocument(data, ref offset);
                case 0x04:
                    return ReadDocument(data, ref offset);
                case 0x05:
                {
                    var length = BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
                    offset += 5; // 长度 + 子类型
                    var bytes = data.Slice(offset, length).ToArray();
                    offset += length;
                    return bytes;
                }
                case 0x06:
                case 0x0A:
                    return null;
                case 0x07:
                    offset += 12;
                    return null;
                case 0x08:
                {
                    var value = data[offset] != 0;
                    offset += 1;
                    return value;
                }
                case 0x09:
                {
                    var value = BinaryPrimitives.ReadInt64LittleEndian(data[offset..]);
                    offset += 8;
                    return value;
                }
                case 0x0B:
                    offset += SkipCString(data, offset);
                    offset += SkipCString(data, offset);
                    return null;
                case 0x0D:
                case 0x0E:
                {
                    var length = BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
                    offset += 4;
                    var text = Encoding.UTF8.GetString(data.Slice(offset, length - 1));
                    offset += length;
                    return text;
                }
                case 0x0F:
                {
                    var length = BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
                    offset += length;
                    return null;
                }
                case 0x10:
                {
                    var value = BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
                    offset += 4;
                    return value;
                }
                case 0x11:
                {
                    var value = BinaryPrimitives.ReadUInt64LittleEndian(data[offset..]);
                    offset += 8;
                    return value;
                }
                case 0x12:
                {
                    var value = BinaryPrimitives.ReadInt64LittleEndian(data[offset..]);
                    offset += 8;
                    return value;
                }
                case 0x13:
                    offset += 16;
                    return null;
                case 0x7F:
                case 0xFF:
                    return null;
                default:
                    throw new InvalidDataException($"不支持的 BSON 类型 0x{type:X2}");
            }
        }

        private static int SkipCString(ReadOnlySpan<byte> data, int offset)
        {
            var length = data[offset..].IndexOf((byte)0);
            if (length < 0) throw new InvalidDataException("BSON 字符串未结束");
            return length + 1;
        }
    }
}
