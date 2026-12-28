using System.Globalization;
using System.IO.Compression;
using fNbt;

namespace PCLCS;

/// <summary>将启动器配置中的多人游戏服务器补入 Java 版的服务器列表。</summary>
public static class McServerList {
    private const int MaxNbtBytes = 16 * 1024 * 1024;
    private const int DefaultPort = 25565;

    public static string Validate(string text) {
        try {
            Parse(text);
            return "";
        } catch (FormatException ex) {
            return ex.Message;
        }
    }

    public static int AddMissing(string gameDirectory, string text) {
        var servers = Parse(text);
        if (servers.Count == 0) return 0;

        var target = Path.Combine(gameDirectory, "servers.dat");
        using var existing = File.Exists(target) ? File.Open(target, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete) : null;
        var document = new NbtFile(new NbtCompound(""), new NbtOptions { ValidateOnRead = true, MaxAllocation = MaxNbtBytes });
        var compression = NbtCompression.None;
        if (existing != null) {
            compression = ReadDocument(document, existing);
        } else {
            // 首次启动时也保留 YOSBR 整合包提供的默认列表。
            var packDefaults = Path.Combine(gameDirectory, "config", "yosbr", "servers.dat");
            if (File.Exists(packDefaults)) {
                using var packFile = File.OpenRead(packDefaults);
                compression = ReadDocument(document, packFile);
            }
        }

        NbtList entries;
        if (document.RootTag.TryGet("servers", out NbtTag tag)) {
            if (tag is not NbtList list || (list.ListType != NbtTagType.Compound &&
                !(list.Count == 0 && list.ListType == NbtTagType.End))) {
                throw new InvalidDataException("servers.dat 的服务器列表格式无法识别。");
            }
            entries = list;
            if (entries.Count == 0) entries.ListType = NbtTagType.Compound;
        } else {
            entries = new NbtList("servers", NbtTagType.Compound);
            document.RootTag.Add(entries);
        }

        var addresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries.OfType<NbtCompound>()) {
            if (entry.TryGet<NbtString>("ip", out var ip) && GetAddressKey(ip.Value) is string key) {
                addresses.Add(key);
            }
        }

        var added = 0;
        foreach (var server in servers) {
            if (!addresses.Add(server.Key)) continue;
            entries.Add(new NbtCompound { new NbtString("name", server.Name), new NbtString("ip", server.Address) });
            added++;
        }
        if (added == 0) return 0;

        Directory.CreateDirectory(gameDirectory);
        var temp = Path.Combine(gameDirectory, ".pcl-servers-" + Guid.NewGuid().ToString("N") + ".tmp");
        try {
            using (var file = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                document.SaveToStream(file, compression);
                file.Flush(flushToDisk: true);
            }
            if (existing == null) {
                File.Move(temp, target);
            } else {
                File.Replace(temp, target, null);
            }
        } finally {
            File.Delete(temp);
        }
        return added;
    }

    private static NbtCompression ReadDocument(NbtFile document, FileStream source) {
        if (source.Length > MaxNbtBytes) throw new InvalidDataException("servers.dat 超出可读取的大小。");
        var gzip = source.ReadByte() == 0x1f && source.ReadByte() == 0x8b;
        source.Position = 0;
        if (!gzip) {
            document.LoadFromStream(source, NbtCompression.None);
            return NbtCompression.None;
        }

        using var unzip = new GZipStream(source, CompressionMode.Decompress, leaveOpen: true);
        using var decoded = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = unzip.Read(buffer, 0, buffer.Length)) != 0) {
            if (decoded.Length + read > MaxNbtBytes) throw new InvalidDataException("servers.dat 解压后超出可读取的大小。");
            decoded.Write(buffer, 0, read);
        }
        decoded.Position = 0;
        document.LoadFromStream(decoded, NbtCompression.None);
        return NbtCompression.GZip;
    }

    private static List<(string Name, string Address, string Key)> Parse(string text) {
        var servers = new List<(string, string, string)>();
        foreach (var item in text.Split([',', '，', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)) {
            if (string.IsNullOrWhiteSpace(item)) continue;
            var separator = item.IndexOfAny([':', '：']);
            if (separator < 0) throw new FormatException($"第 {servers.Count + 1} 项缺少名称与地址之间的冒号。");
            var name = item.Substring(0, separator).Trim();
            var address = item.Substring(separator + 1).Trim();
            if (name.Length == 0 || name.Length > 21845 || name.Any(char.IsControl)) {
                throw new FormatException($"第 {servers.Count + 1} 项的服务器名称无效。");
            }
            var key = GetAddressKey(address) ?? throw new FormatException($"第 {servers.Count + 1} 项的服务器地址或端口无效。");
            servers.Add((name, address, key));
        }
        return servers;
    }

    private static string? GetAddressKey(string address) {
        if (address.Length == 0 || address.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))) return null;
        var host = address;
        var port = DefaultPort;
        if (host[0] == '[') {
            var close = host.IndexOf(']');
            if (close < 0) return null;
            var suffix = host.Substring(close + 1);
            if (suffix.Length != 0 && (suffix[0] != ':' || !TryParsePort(suffix.Substring(1), out port))) return null;
            host = host.Substring(1, close - 1);
            if (Uri.CheckHostName(host) != UriHostNameType.IPv6) return null;
        } else if (Uri.CheckHostName(host) != UriHostNameType.IPv6) {
            var colon = host.IndexOf(':');
            if (colon >= 0) {
                if (!TryParsePort(host.Substring(colon + 1), out port)) return null;
                host = host.Substring(0, colon);
            }
            if (Uri.CheckHostName(host) is not (UriHostNameType.Dns or UriHostNameType.IPv4)) return null;
        }

        if (IPAddress.TryParse(host, out var ip)) {
            host = ip.ToString();
        } else {
            try {
                host = new IdnMapping().GetAscii(host);
            } catch (ArgumentException) {
                return null;
            }
        }
        return $"[{host}]:{port.ToString(CultureInfo.InvariantCulture)}";
    }

    private static bool TryParsePort(string text, out int port) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1 and <= 65535;
}
