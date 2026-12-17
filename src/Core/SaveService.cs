using System;
using System.IO;
using System.Text.Json;

namespace PurrKitchen.Core
{
    /// <summary>Minimal file abstraction so save logic is unit-testable without a device.</summary>
    public interface ITextStore
    {
        bool Exists(string path);
        string Read(string path);
        void Write(string path, string content);
        void Move(string src, string dst);   // overwrite allowed
        void Copy(string src, string dst);
    }

    /// <summary>Real files under a directory (user:// on device, a folder in tests).</summary>
    public sealed class FileTextStore : ITextStore
    {
        private readonly string _root;
        public FileTextStore(string root) { _root = root; Directory.CreateDirectory(root); }
        private string Full(string p) => Path.Combine(_root, p.Replace('/', Path.DirectorySeparatorChar));
        public bool Exists(string path) => File.Exists(Full(path));
        public string Read(string path) => File.ReadAllText(Full(path));
        public void Write(string path, string content) { Directory.CreateDirectory(Path.GetDirectoryName(Full(path))); File.WriteAllText(Full(path), content); }
        public void Move(string src, string dst) { Directory.CreateDirectory(Path.GetDirectoryName(Full(dst))); File.Move(Full(src), Full(dst), true); }
        public void Copy(string src, string dst) { Directory.CreateDirectory(Path.GetDirectoryName(Full(dst))); File.Copy(Full(src), Full(dst), true); }
    }

    public sealed class InMemoryTextStore : ITextStore
    {
        public readonly System.Collections.Generic.Dictionary<string, string> Files =
            new System.Collections.Generic.Dictionary<string, string>();
        public bool Exists(string path) => Files.ContainsKey(path);
        public string Read(string path) => Files[path];
        public void Write(string path, string content) => Files[path] = content;
        public void Move(string src, string dst) { Files[dst] = Files[src]; Files.Remove(src); }
        public void Copy(string src, string dst) => Files[dst] = Files[src];
        /// <summary>Test hook: mangle a file to simulate corruption.</summary>
        public void Corrupt(string path) => Files[path] = "{ not json !!";
    }

    /// <summary>
    /// Atomic local save (spec §6):
    ///   write save.json.tmp -> copy current save.json to save.json.bak -> rename tmp over main.
    /// A crash mid-write therefore leaves either the old main or the backup intact.
    /// Load falls back main -> backup -> fresh state. Cloud sync can later be
    /// layered on this same DTO (Version field is the migration hook).
    /// </summary>
    public sealed class SaveService
    {
        public const string MainFile = "save.json";
        public const string BackupFile = "save.json.bak";
        public const string TempFile = "save.json.tmp";

        private readonly ITextStore _store;
        // IncludeFields is essential: PlayerState DTOs use public fields.
        private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions { WriteIndented = false, IncludeFields = true };

        public SaveService(ITextStore store) { _store = store; }

        public string Serialize(PlayerState state) => JsonSerializer.Serialize(state, JsonOpts);

        public void Save(PlayerState state, DateTime utcNow)
        {
            state.LastSaveUtcIso = utcNow.ToString("o");
            _store.Write(TempFile, Serialize(state));
            if (_store.Exists(MainFile)) _store.Copy(MainFile, BackupFile);
            _store.Move(TempFile, MainFile);
        }

        public PlayerState Load()
        {
            foreach (var file in new[] { MainFile, BackupFile })
            {
                if (!_store.Exists(file)) continue;
                try
                {
                    var state = JsonSerializer.Deserialize<PlayerState>(_store.Read(file), JsonOpts);
                    if (state != null && state.Version >= 1)
                    {
                        state.Settings = state.Settings ?? new Settings();
                        state.Cats = state.Cats ?? new System.Collections.Generic.List<CatInstance>();
                        state.DiscoveredCatTypes = state.DiscoveredCatTypes ?? new System.Collections.Generic.List<string>();
                        state.OwnedItems = state.OwnedItems ?? new System.Collections.Generic.List<string>();
                        state.PlacedItems = state.PlacedItems ?? new System.Collections.Generic.List<PlacedItem>();
                        state.DailyQuestProgress = state.DailyQuestProgress ?? new System.Collections.Generic.Dictionary<string, int>();
                        state.DailyQuestIds = state.DailyQuestIds ?? new System.Collections.Generic.List<string>();
                        state.ClaimedQuests = state.ClaimedQuests ?? new System.Collections.Generic.List<string>();
                        state.UnlockedAchievements = state.UnlockedAchievements ?? new System.Collections.Generic.List<string>();
                        state.GrantedPerks = state.GrantedPerks ?? new System.Collections.Generic.List<string>();
                        return state;
                    }
                }
                catch (Exception) { /* corrupt file: fall through to backup/fresh */ }
            }
            return new PlayerState();
        }
    }
}
