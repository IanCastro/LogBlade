using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

internal static class DisplayParserRuleStore
{
    public static string StorePath => PortableConfigurationPaths.ParserRulesPath;

    public static List<DisplayParserRule> Load()
    {
        return TryLoad(StorePath, out List<DisplayParserRule> rules, out _)
            ? rules
            : new List<DisplayParserRule>();
    }

    public static bool TryLoad(out List<DisplayParserRule> rules, out Exception? error) =>
        TryLoad(StorePath, out rules, out error);

    internal static bool TryLoad(string path, out List<DisplayParserRule> rules, out Exception? error)
    {
        try
        {
            List<DisplayParserRule> loaded = Read(path);
            if (loaded.Exists(rule => rule.Id is null))
            {
                try
                {
                    // Another instance may have migrated or edited this list since the first read.
                    WithWriteLock(path, () => loaded = Read(path, migrate: true));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Keep the first read: it contains only IDs that were actually persisted.
                    AppLog.Instance.Error("parser.id_migration_failed", "using_legacy_names",
                        new LogField("path", path), new LogField("reason", ex.Message));
                }
            }

            rules = loaded;
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
        {
            rules = new List<DisplayParserRule>();
            error = ex;
            return false;
        }
    }

    private static List<DisplayParserRule> Read(string path, bool migrate = false)
    {
        JsonArray entries;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            entries = ReadEntries(stream);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return [];
        }

        var rules = new List<DisplayParserRule>(entries.Count);
        var ids = new HashSet<Guid>();
        bool changed = false;
        foreach (JsonNode? node in entries)
        {
            if (node is not JsonObject entry)
            {
                throw new JsonException("Expected a parser rule object.");
            }

            DisplayParserRule rule;
            try
            {
                rule = entry.Deserialize(LogBladeJsonSerializerContext.Default.DisplayParserRule)!;
            }
            catch (InvalidOperationException ex)
            {
                // JsonNode defers decoding escaped strings until the entry is materialized.
                throw new JsonException("Invalid JSON in a parser rule.", ex);
            }

            if (rule.Stages is not { Count: > 0 })
            {
                continue;
            }

            if (entry["Id"] is JsonValue value && value.TryGetValue(out string? text) &&
                Guid.TryParse(text, out Guid id) && id != Guid.Empty && ids.Add(id))
            {
                rule.Id = id;
            }
            else if (migrate)
            {
                entry["Id"] = AssignNewIdentity(rule).ToString("N");
                changed = true;
            }

            rules.Add(rule);
        }

        // Patch only the local metadata. Preserve unknown fields and ignored entries on migration.
        if (changed)
        {
            WriteAtomic(path, entries);
        }

        return rules;
    }

    private static JsonArray ReadEntries(Stream stream)
    {
        Span<byte> header = stackalloc byte[4];
        int length = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        stream.Position = 0;
        // Validate the whole input before a migration can write replacement characters back to disk.
        Encoding encoding = header[..length] switch
        {
            [0xFF, 0xFE, 0, 0] => new UTF32Encoding(bigEndian: false, byteOrderMark: true, throwOnInvalidCharacters: true),
            [0, 0, 0xFE, 0xFF] => new UTF32Encoding(bigEndian: true, byteOrderMark: true, throwOnInvalidCharacters: true),
            [0xFF, 0xFE, ..] => new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true),
            [0xFE, 0xFF, ..] => new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true),
            _ => new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true)
        };
        using var reader = new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        return JsonNode.Parse(reader.ReadToEnd()) as JsonArray ?? throw new JsonException("Expected a list of parser rules.");
    }

    internal static Guid AssignNewIdentity(DisplayParserRule rule)
    {
        Guid id = Guid.NewGuid();
        rule.Id = id;
        return id;
    }

    internal static void Save(string path, IReadOnlyList<DisplayParserRule> rules,
        (DisplayParserRule Rule, string OriginalName)? legacyEdit = null) =>
        WithWriteLock(path, () =>
        {
            var entries = new JsonArray();
            var ids = new HashSet<Guid>();
            Dictionary<string, Guid>? migrated = null;
            var assigned = new List<(DisplayParserRule Rule, Guid Id)>();
            foreach (DisplayParserRule rule in rules)
            {
                if (rule.Id is not Guid id)
                {
                    // A legacy editor may still be open after a different instance migrated the file.
                    migrated ??= ReadPersistedIds(path);
                    string name = legacyEdit is { } edit && ReferenceEquals(rule, edit.Rule) ? edit.OriginalName : rule.Name;
                    id = migrated.TryGetValue(name, out Guid existing) ? existing : Guid.NewGuid();
                    assigned.Add((rule, id));
                }

                if (id == Guid.Empty || !ids.Add(id))
                {
                    throw new ArgumentException("Parser rules must have distinct, nonempty IDs.", nameof(rules));
                }

                JsonNode entry = JsonSerializer.SerializeToNode(rule, LogBladeJsonSerializerContext.Default.DisplayParserRule)!;
                entry["Id"] = id.ToString("N");
                entries.Add(entry);
            }

            WriteAtomic(path, entries);
            foreach (var (rule, id) in assigned)
            {
                rule.Id = id;
            }
        });

    private static Dictionary<string, Guid> ReadPersistedIds(string path)
    {
        var ids = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (DisplayParserRule rule in Read(path))
        {
            if (rule.Id is Guid id)
            {
                ids.TryAdd(rule.Name, id);
            }
        }

        return ids;
    }

    internal static void WithWriteLock(string path, Action write)
    {
        string canonical = Path.GetFullPath(path).ToUpperInvariant();
        string name = "Global\\LogBlade.Configuration." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        using var mutex = new Mutex(false, name);
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(2)))
            {
                throw new IOException("Timed out waiting to update the configuration.");
            }
        }
        catch (AbandonedMutexException)
        {
        }

        try
        {
            write();
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    internal static void WriteAtomic(string path, JsonNode entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        string temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
                entries.WriteTo(writer);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
