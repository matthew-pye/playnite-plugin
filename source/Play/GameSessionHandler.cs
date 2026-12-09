using Emunight;

using Graviton.Models;
using Graviton.Models.Notifications;
using Graviton.Models.ROM;
using Graviton.Notifications;
using Graviton.Saves;

using Playnite;

using System.IO;

using static Playnite.Plugin;

namespace Graviton.Play
{
    public class GameSessionHandler
    {
        private IGravitonContext _plugin;
        private IPlayniteApi _playniteAPI;
        private GravitonLogger _logger;

        private IPowerShellRuntime? _psRuntime;

        private SaveController SaveController => _plugin.SaveController!;
        private ScreenshotService ScreenshotCapture;
        private SaveWatcher SaveWatcher;

        private RomMRomLocal? ROM;
        private EmulatorMapping? Mapping;
        private IReadOnlyDictionary<string, object>? StartProperties;

        public int? GameID;

        public bool IsAGameRunning { get; private set; } = false;

        internal GameSessionHandler(IGravitonContext plugin, IPlayniteApi playniteAPI, GravitonLogger logger)
        {
            _plugin = plugin;
            _playniteAPI = playniteAPI;
            _logger = logger;

            ScreenshotCapture = new(plugin, playniteAPI, logger);
            SaveWatcher = new(plugin, playniteAPI, logger, ScreenshotCapture);
        }

        public async Task GameStarting(OnGameStartingEventArgs args)
        {
            // Set GameID
            var gameID = int.Parse(args.Game.LibraryGameId ?? "-1");

            if (IsAGameRunning)
            {
                GravitonNotify.Notify("graviton.sync.alreadyrunning", Loc.GetString("SyncAlreadyRunning"), GravitonSeverity.Info);
                args.CancelStartup = true;
                return;
            }

            GameID = gameID;

            if (GameID == null || GameID == -1)
            {
                GravitonNotify.Notify("graviton.gameID.isEmpty", Loc.GetString("GameIDMissing"), GravitonSeverity.Error);
                args.CancelStartup = true;
                return;
            }

            // Find ROM in ImportedGames
            ROM = _plugin.ImportedGames.FirstOrDefault(x => x.Key == gameID).Value ?? null;
            if (ROM == null)
            {
                GravitonNotify.Notify("graviton.game.notfound", Loc.GetString("GameNotFoundSkipSync", ("GameId", gameID)), GravitonSeverity.Info);
                args.CancelStartup = true;
                return;
            }

            // Find Mapping
            var mapping = _plugin.Settings.Mappings.FirstOrDefault(x => x.MappingId == ROM.MappingID);
            if (mapping == null)
            {
                GravitonNotify.Notify("graviton.game.notfound", Loc.GetString("GameNotFoundSkipSync", ("GameId", gameID)), GravitonSeverity.Info);
                args.CancelStartup = true;
                return;
            }
            Mapping = mapping;

            // Check StartProperties contains both keys for the ROM Path and the Emulator Path
            // this means in the 2 other functions GameStarted & GameStopped don't need to check for the keys as the startup will be cancelled if it fails to find them
            if (!args.StartProperties.ContainsKey("ImagePath") || !args.StartProperties.ContainsKey("EmulatorDir"))
            {
                GravitonNotify.Notify("graviton.gamestarting.propertynotfound", Loc.GetString("StartPropertiesMissing"), GravitonSeverity.Info);
                args.CancelStartup = true;
                return;
            }
            StartProperties = args.StartProperties;

            // Check if save needs syncing before starting game
            //if (ROM.CuurentSave != null)
            //{
            //
            //}

            // Run game start script from Emunight
            if (Mapping.IsImportedEmulator)
            {
                var emulator = Mapping.Emulator as ImportedEmulator;
                var profilesettings = emulator?.ProfileSettings?.FirstOrDefault(x => x.ProfileId == mapping.Profile?.Id);

                if (profilesettings != null)
                {
                    await RunLifecycleScriptAsync(profilesettings.StartingScript, args.Game, StartProperties["ImagePath"] as string ?? "", StartProperties["EmulatorDir"] as string);
                }
                else
                {
                    GravitonNotify.Notify("graviton.gamestarting.profilesettingsnotfound", Loc.GetString("LifecycleProfileSettingsMissing"), GravitonSeverity.Warn);
                }

            }
            else if (Mapping.IsCustomEmulator)
            {
                var emulator = Mapping.Emulator as CustomEmulator;

                if (emulator != null)
                {
                    await RunLifecycleScriptAsync(emulator.StartingScript, args.Game, StartProperties["ImagePath"] as string, StartProperties["EmulatorDir"] as string);
                }
                else
                {
                    GravitonNotify.Notify("graviton.gamestarting.emulatornotfound", Loc.GetString("LifecycleEmulatorMissing"), GravitonSeverity.Warn);
                }
            }


            IsAGameRunning = true;
        }

        public async Task GameStarted(OnGameStartedEventArgs args)
        {
            if (!IsAGameRunning || int.Parse(args.StartingArgs.Game.LibraryGameId ?? "-1") != GameID)
                return;

            if (ROM == null)
                return;

            // Run game started script from Emunight
            if (Mapping!.IsImportedEmulator)
            {
                var emulator = Mapping.Emulator as ImportedEmulator;
                var profilesettings = emulator?.ProfileSettings?.FirstOrDefault(x => x.ProfileId == Mapping.Profile?.Id);

                if (profilesettings != null)
                {
                    await RunLifecycleScriptAsync(profilesettings.StartedScript, args.StartingArgs.Game, StartProperties!["ImagePath"] as string, StartProperties!["EmulatorDir"] as string);
                }
                else
                {
                    GravitonNotify.Notify("graviton.gamestarting.profilesettingsnotfound", Loc.GetString("LifecycleProfileSettingsMissing"), GravitonSeverity.Warn);
                }

            }
            else if (Mapping!.IsCustomEmulator)
            {
                var emulator = Mapping.Emulator as CustomEmulator;

                if (emulator != null)
                {
                    await RunLifecycleScriptAsync(emulator.StartedScript, args.StartingArgs.Game, StartProperties!["ImagePath"] as string, StartProperties!["EmulatorDir"] as string);
                }
                else
                {
                    GravitonNotify.Notify("graviton.gamestarting.emulatornotfound", Loc.GetString("LifecycleEmulatorMissing"), GravitonSeverity.Warn);
                }
            }

            // Start activity session on RomM
            if (_plugin.Settings.KeepStatusSynced)
                _ = _plugin.StatusController?.StartActivityHeartbeat(GameID ?? -1);

            // Start screenshot capture for save screenshots
            //if (ROM.LocalSave != null && _plugin.Settings.CaptureScreenshots)
            //{
            //    if (ROM.LocalSave.SourceFilePaths.Count > 0 && Mapping != null)
            //    {
            //        var paths = ROM.LocalSave.SourceFilePaths.Select(x => x.Replace(EmulatorMapping.SavePathToken, Mapping.SavePath)).ToList();
            //    
            //        SaveWatcher!.Setup(paths);
            //    
            //        var maxFrames = Math.Max(1, _plugin.Settings.SecondsBeforeSave);
            //        await ScreenshotCapture!.Setup(args.StartedArgs.StartedProcessId, maxFrames);
            //    
            //        await ScreenshotCapture.Start();
            //        await SaveWatcher.Start();
            //        
            //    }
            //}

        }

        public async Task GameStopped(OnGameStoppedEventArgs args)
        {
            var stoppedTime = DateTime.UtcNow;

            if (!IsAGameRunning || int.Parse(args.StartingArgs.Game.LibraryGameId ?? "-1") != GameID)
                return;

            IsAGameRunning = false;

            // Stop activity session on RomM
            if (_plugin.Settings.KeepStatusSynced)
                _ = _plugin.StatusController?.StopActivityHeartbeat(args.StartingArgs.Game.LibraryGameId!, stoppedTime, args.StoppedArgs.SessionLength * 1000);

            if (ROM == null)
                return;

            // Run stopped game script from Emunight
            if (Mapping!.IsImportedEmulator)
            {
                var emulator = Mapping.Emulator as ImportedEmulator;
                var profilesettings = emulator?.ProfileSettings?.FirstOrDefault(x => x.ProfileId == Mapping.Profile?.Id);

                if (profilesettings != null)
                {
                    await RunLifecycleScriptAsync(profilesettings.StoppedScript, args.StartingArgs.Game, StartProperties!["ImagePath"] as string, StartProperties!["EmulatorDir"] as string);
                }
                else
                {
                    GravitonNotify.Notify("graviton.gamestarting.profilesettingsnotfound", Loc.GetString("LifecycleProfileSettingsMissing"), GravitonSeverity.Warn);
                }

            }
            else if (Mapping!.IsCustomEmulator)
            {
                var emulator = Mapping.Emulator as CustomEmulator;

                if (emulator != null)
                {
                    await RunLifecycleScriptAsync(emulator.StoppedScript, args.StartingArgs.Game, StartProperties!["ImagePath"] as string, StartProperties!["EmulatorDir"] as string);
                }
                else
                {
                    GravitonNotify.Notify("graviton.gamestarting.emulatornotfound", Loc.GetString("LifecycleEmulatorMissing"), GravitonSeverity.Warn);
                }
            }

            // Stop screenshot capture
            _ = SaveWatcher!.Stop();
            await ScreenshotCapture!.Stop();

            // Check to see if save needs uploading
            //if (ROM.LocalSave != null)
            //{
            //    
            //}

            _psRuntime?.Dispose();

        }

        public async Task GameCancelled(OnGameStartupCancelledEventArgs args)
        {
            IsAGameRunning = false;

            await SaveWatcher.Stop();
            await ScreenshotCapture.Stop();

            _psRuntime?.Dispose();
            _psRuntime = null;
        }

        private async Task RunLifecycleScriptAsync(string? script, Game game, string? romPath, string? emulatorDir)
        {
            if (string.IsNullOrWhiteSpace(script))
                return;

            _psRuntime ??= _playniteAPI.CreatePowerShellRuntime(new CreatePowerShellrutimeArgs
            {
                RuntimeName = $"Graviton_{game.LibraryGameId}"
            });

            var vars = StartProperties!.ToDictionary();
            var workDir = Path.GetDirectoryName(romPath) ?? emulatorDir ?? string.Empty;
            var result = await _psRuntime.ExecuteAsync(script, workDir, vars);

            if (result.Error != null)
                GravitonNotify.Notify("graviton.script.error", Loc.GetString("EmulatorScriptFailed", ("Error", result.Error.Message)), GravitonSeverity.Error);
            
        }

    }
}