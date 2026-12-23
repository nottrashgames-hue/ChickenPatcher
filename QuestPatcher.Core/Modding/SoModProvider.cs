using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using QuestPatcher.Core.Models;
using Serilog;

namespace QuestPatcher.Core.Modding
{
    /// <summary>
    /// Provider that loads raw Scotland2 <c>.so</c> mods (no <c>.qmod</c> wrapper).
    ///
    /// The imported .so is stored under the Chicken Patcher data directory and copied
    /// into the Scotland2 late mods directory to install it. Install state is derived
    /// from whether the file is present in that directory, so no extra per-mod state
    /// needs persisting beyond the file name.
    /// </summary>
    public class SoModProvider : ConfigModProvider
    {
        public override string ConfigSaveId => "so";

        public override string FileExtension => "so";

        /// <summary>
        /// The raw .so mods currently registered to this provider, keyed by file name.
        /// </summary>
        public Dictionary<string, SoMod> ModsById { get; } = new();

        private readonly ModManager _modManager;
        private readonly Config _config;
        private readonly AndroidDebugBridge _debugBridge;

        /// <summary>
        /// Directory where imported .so files are kept so they can be re-installed after
        /// being disabled. Ends with a slash so device paths stay forward-slashed.
        /// </summary>
        private string StoreDir => $"/sdcard/QuestPatcher/{_config.AppId}/rawSoMods/";

        public SoModProvider(ModManager modManager, Config config, AndroidDebugBridge debugBridge)
        {
            _modManager = modManager;
            _config = config;
            _debugBridge = debugBridge;
        }

        /// <summary>
        /// The device path where the stored copy of the given .so lives.
        /// </summary>
        public string GetStorePath(string fileName) => Path.Combine(StoreDir, fileName);

        public override async Task<IMod> LoadFromFile(string modPath)
        {
            string fileName = Path.GetFileName(modPath);
            Log.Information("Importing raw .so mod: {FileName}", fileName);

            // Keep a persistent copy so the mod can be toggled off/on without re-importing.
            await _debugBridge.CreateDirectory(StoreDir);
            await _debugBridge.UploadFile(modPath, GetStorePath(fileName));

            // If a mod with this file name already exists, unregister it first so we don't
            // end up with a duplicate entry in the mod list / config.
            if (ModsById.TryGetValue(fileName, out var existing))
            {
                Log.Information("Replacing existing raw .so mod {FileName}", fileName);
                _modManager.ModRemovedCallback(existing);
                ModsById.Remove(fileName);
            }

            var mod = new SoMod(this, fileName, new SemanticVersioning.Version(1, 0, 0), _debugBridge, _modManager);
            ModsById[fileName] = mod;
            _modManager.ModLoadedCallback(mod);

            Log.Information("Raw .so mod import complete");
            return mod;
        }

        public override async Task DeleteMod(IMod genericMod)
        {
            var mod = AssertSoMod(genericMod);

            if (mod.IsInstalled)
            {
                await mod.Uninstall();
            }

            Log.Information("Removing raw .so mod {ModId} . . .", mod.Id);
            try
            {
                await _debugBridge.DeleteFile(GetStorePath(mod.FileName));
            }
            catch (AdbException ex)
            {
                Log.Warning(ex, "Failed to delete stored copy of .so mod {ModId}", mod.Id);
            }

            ModsById.Remove(mod.FileName);
            _modManager.ModRemovedCallback(mod);
        }

        public override async Task LoadModsStatus()
        {
            var lateMods = await _debugBridge.ListDirectoryFiles(_modManager.Sl2LateModsPath, true);
            foreach (var mod in ModsById.Values)
            {
                mod.IsInstalled = lateMods.Contains(mod.FileName);
            }
        }

        public override void ClearMods()
        {
            ModsById.Clear();
        }

        // Raw .so mods are a Chicken Patcher addition with no legacy on-device format.
        public override Task LoadLegacyMods() => Task.CompletedTask;

        public override IMod Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var data = JsonSerializer.Deserialize<SoModData>(ref reader, options);
            if (data == null || string.IsNullOrEmpty(data.FileName))
            {
                throw new JsonException("Invalid raw .so mod entry (missing file name)");
            }

            SemanticVersioning.Version version;
            if (!SemanticVersioning.Version.TryParse(data.Version, out version!))
            {
                version = new SemanticVersioning.Version(1, 0, 0);
            }

            var mod = new SoMod(this, data.FileName, version, _debugBridge, _modManager);
            ModsById[data.FileName] = mod;
            return mod;
        }

        public override void Write(Utf8JsonWriter writer, IMod value, JsonSerializerOptions options)
        {
            var mod = AssertSoMod(value);
            JsonSerializer.Serialize(writer, new SoModData
            {
                FileName = mod.FileName,
                Version = mod.Version.ToString()
            }, options);
        }

        private SoMod AssertSoMod(IMod genericMod)
        {
            if (genericMod is SoMod mod)
            {
                return mod;
            }
            throw new ArgumentException("Passed non-.so mod to the .so mod provider");
        }

        /// <summary>
        /// Minimal persisted state for a raw .so mod.
        /// </summary>
        private class SoModData
        {
            public string FileName { get; set; } = "";
            public string Version { get; set; } = "1.0.0";
        }
    }
}
