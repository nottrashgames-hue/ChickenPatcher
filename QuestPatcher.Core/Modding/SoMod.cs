using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using QuestPatcher.Core.Models;
using Serilog;

namespace QuestPatcher.Core.Modding
{
    /// <summary>
    /// A mod loaded directly from a raw Scotland2 late_load <c>.so</c> file, with no
    /// <c>.qmod</c> wrapper or manifest. Chicken Patcher stores the file and copies it
    /// into the Scotland2 late mods directory to install it.
    ///
    /// A raw .so has no manifest, so it has no dependencies, libraries, file copies or
    /// cover image, and it is never a library. It targets Scotland2 only (that is the
    /// loader that loads loose .so mods), and has no target package version, so it is
    /// never flagged as "outdated" on import.
    /// </summary>
    public class SoMod : IMod
    {
        public IModProvider Provider => _provider;

        private readonly SoModProvider _provider;

        /// <summary>
        /// The on-disk file name of the mod, e.g. "libmymod.so". Used as the file name
        /// in both the store directory and the Scotland2 late mods directory.
        /// </summary>
        public string FileName { get; }

        public string Id => FileName;
        public string Name => FileName;
        public string? Description => "Raw Scotland2 .so mod (no manifest)";
        public SemanticVersioning.Version Version { get; }
        public string? PackageVersion => null;
        public string Author => "Unknown";
        public string? Porter => null;
        public bool IsLibrary => false;
        public IEnumerable<FileCopyType> FileCopyTypes => _noCopyTypes;
        private static readonly FileCopyType[] _noCopyTypes = System.Array.Empty<FileCopyType>();

        // Loose .so mods are only loaded by Scotland2.
        public ModLoader ModLoader => ModLoader.Scotland2;

        public bool IsInstalled
        {
            get => _isInstalled;
            set
            {
                if (_isInstalled != value)
                {
                    _isInstalled = value;
                    NotifyPropertyChanged();
                }
            }
        }
        private bool _isInstalled;

        public event PropertyChangedEventHandler? PropertyChanged;

        private readonly AndroidDebugBridge _debugBridge;
        private readonly ModManager _modManager;

        public SoMod(SoModProvider provider, string fileName, SemanticVersioning.Version version, AndroidDebugBridge debugBridge, ModManager modManager)
        {
            _provider = provider;
            FileName = fileName;
            Version = version;
            _debugBridge = debugBridge;
            _modManager = modManager;
        }

        /// <summary>
        /// Full path to this mod's file in the Scotland2 late mods directory.
        /// </summary>
        private string LateModPath => Path.Combine(_modManager.Sl2LateModsPath, FileName);

        public async Task Install()
        {
            if (IsInstalled)
            {
                Log.Debug("Mod {ModId} is already installed. Not installing", Id);
                return;
            }

            Log.Information("Installing raw .so mod {ModId} to Scotland2 late mods", Id);
            await _debugBridge.CreateDirectory(_modManager.Sl2LateModsPath);
            await _debugBridge.CopyFiles(new List<KeyValuePair<string, string>>
            {
                new(_provider.GetStorePath(FileName), LateModPath)
            });
            await _debugBridge.Chmod(new List<string> { LateModPath }, "+r");

            IsInstalled = true;
        }

        public async Task Uninstall()
        {
            if (!IsInstalled)
            {
                Log.Debug("Mod {ModId} is already uninstalled. Not uninstalling", Id);
                return;
            }

            Log.Information("Uninstalling raw .so mod {ModId} . . .", Id);
            try
            {
                await _debugBridge.DeleteFile(LateModPath);
            }
            catch (AdbException ex)
            {
                Log.Warning(ex, "Failed to delete .so mod file - was it removed outside of Chicken Patcher?");
            }

            IsInstalled = false;
        }

        // Raw .so mods have no cover image.
        public Task<Stream?> OpenCover() => Task.FromResult<Stream?>(null);

        private void NotifyPropertyChanged([CallerMemberName] string propertyName = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
