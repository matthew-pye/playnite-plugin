using Graviton.Models;
using Graviton.Models.Notifications;
using Graviton.Models.ROM;
using Graviton.Models.Saves;
using Graviton.Notifications;


using SharpCompress.Archives;
using SharpCompress.Archives.Zip;
using SharpCompress.Common;

using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;

namespace Graviton.Saves
{
    public class SaveManager
    {
        private const string StagingFileName = "staging.json";
        private const string ParkedFileName = "staging.parked.json";

        private IGravitonContext _plugin;
        private GravitonLogger _logger;

        private string _backupPath;
        private string _generalStagingPath;

        private ConcurrentQueue<SnapshotPushRequest> snapshotRequestsQueue = new();
        private DateTime lastPush = DateTime.MinValue;
        private CancellationTokenSource? _queueCts;

        internal SaveManager(IGravitonContext plugin, GravitonLogger logger) 
        {
            _plugin = plugin;
            _logger = logger;

            _backupPath = Path.Combine(plugin.PluginDataPath, "Vault", "Backups");
            _generalStagingPath = Path.Combine(plugin.PluginDataPath, "Vault", "Staging");

            Directory.CreateDirectory(_backupPath);
            Directory.CreateDirectory(_generalStagingPath);
        }

        public void Initialize()
        {
            RestorePendingSnapshots();

            if (_plugin.Settings.SaveSyncEnabled)
                EnableSyncQueue();
        }

        public async Task TryPullSave(RomMRomLocal rom, PlaythroughLocal playthough, SnapshotLocal snapshot)
        {
            var mapping = _plugin.Settings.Mappings.FirstOrDefault(x => x.MappingId == rom.MappingID);
            if (mapping == null || string.IsNullOrWhiteSpace(mapping.SaveLocation))
            {
                _logger.Error($"Failed to find mapping {rom.MappingID}, cannot download snapshot");
                return;
            }

            (string Path, string Hash)? pullResult = null;

            if(mapping.FoundSaveType == SaveLayoutTypes.Card || mapping.SaveType == SaveLayoutTypes.Card)
            {
                pullResult = await _plugin.SaveController!.SyncManager.TryPullCardSnapshot(snapshot);
                if (!pullResult.HasValue)
                    return;
            }
            else
            {
                pullResult = await _plugin.SaveController!.SyncManager.TryPullSnapshot(snapshot);
                if (!pullResult.HasValue)
                    return;
            }

            List<string> overwritingFiles = new();

            bool isSingleFile = !(ArchiveFactory.IsArchive(pullResult.Value.Path, out var arcType));

            if (playthough.HeldSnapshotId == null)
            {
                if (isSingleFile)
                {
                    var savePath = Path.Combine(mapping.SaveLocation, Path.GetFileName(pullResult.Value.Path));
                    if (File.Exists(savePath))
                        overwritingFiles.Add(savePath);

                    playthough.SavePaths = new List<string> { savePath.Replace(mapping.SaveLocation, EmulatorMapping.SavePathToken) };
                }
                else
                {
                    // TODO: Check if files in the archive are going to overwrite files that aleady exist
                }
            }

            if(overwritingFiles.Count > 0)
            {
                // TODO: Warn user and ask if they want to overwrite files when no save has previously be downloaded for this playthrough
            }

            if (isSingleFile)
            {
                var finalPath = playthough.SavePaths[0].Replace(EmulatorMapping.SavePathToken, mapping.SaveLocation);

                for (int i = 0; i < 3; i++)
                {
                    try
                    {
                        File.Copy(pullResult.Value.Path, $"{finalPath}.tmp", true);
                        File.Move($"{finalPath}.tmp", finalPath, true);

                        var fileHash = await GravitonHelper.GenerateContentHash(finalPath);

                        if (fileHash == pullResult.Value.Hash)
                        {
                            var saveSize = new FileInfo(finalPath).Length;
                            string FormattedSize = "";

                            // TODO: Move into a general plugin helper class along with packing/unpacking & hashing
                            if (saveSize <= 0)
                            {
                                FormattedSize = Playnite.Loc.GetString("Unknown");
                            }
                            else if (saveSize < 1000)
                            {
                                FormattedSize = $"{saveSize} B";
                            }
                            else if (saveSize < 1000000)
                            {
                                FormattedSize = $"{((float)saveSize / 1000).ToString("F1")}KB";
                            }
                            else
                            {
                                FormattedSize = $"{((float)saveSize / 1000000).ToString("F1")}MB";
                            }

                            playthough.HeldSnapshotId = snapshot.Id;
                            playthough.HeldHash = fileHash;
                            rom.Save();

                            GravitonNotify.Notify("graviton.save.download.success", $"{rom.Name} save downloaded ({FormattedSize})", GravitonSeverity.Success);
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.Error($"Failed to copy save to save directory: {ex}");
                    }
                }

                if (File.Exists($"{finalPath}.tmp"))
                    File.Delete($"{finalPath}.tmp");
            }
            else
            {
                // TODO: Unpack Save
            }
        }

        public async Task StageNewSnapshot(RomMRomLocal rom, PlaythroughLocal playthough)
        {
            if (playthough.SavePaths.Count < 1)
            {
                _logger.Error("Playthrough has no set save paths, cannot create new snapshot");
                return;
            }

            var mapping = _plugin.Settings.Mappings.FirstOrDefault(x => x.MappingId == rom.MappingID);
            if (mapping == null)
            {
                _logger.Error($"Failed to find mapping {rom.MappingID}, cannot create new snapshot");
                return;
            }

            var saveType = mapping.SaveType == SaveLayoutTypes.Auto ? mapping.FoundSaveType : mapping.SaveType;
            if (saveType == null)
            {
                _logger.Error("Cannot stage new save as mapping has unknown save layout");
                return;
            }

            if (string.IsNullOrWhiteSpace(mapping.SaveLocation))
            {
                _logger.Error("Cannot stage new save as mapping has no save location set");
                return;
            }

            var layout = saveType.Value;
            var isSingleFile = layout == SaveLayoutTypes.Single || layout == SaveLayoutTypes.Card;

            if(layout == SaveLayoutTypes.Card && string.IsNullOrWhiteSpace(rom.TitleID))
            {
                _logger.Error("Cannot stage new save for this game as the save type is `Card` and it has no set titleID set");
                return;
            }

            var newrequest = new SnapshotPushRequest
            {
                RomId = rom.Id,

                LocalPlaythroughId = playthough.LocalID,
                ChannelId = playthough.ChannelId,
                ChannelLabel = playthough.Name,
                ChannelPendingCreate = playthough.Status == ChannelStatus.PendingCreate,
            };

            var stagingRoot = Path.Combine(_generalStagingPath, newrequest.Id.ToString());
            var filesDir = Path.Combine(stagingRoot, "files");
            Directory.CreateDirectory(filesDir);

            // Anything that fails or returns before the request is queued deletes the staging folder
            var queued = false;

            try
            {
                newrequest.StagedPath = isSingleFile ? Path.Combine(filesDir, Path.GetFileName(playthough.SavePaths[0])) : Path.Combine(filesDir, rom.FileName + ".zip");

                if (!await TryCopyFilesIntoStagingDirectory(layout, mapping.SaveLocation, playthough.SavePaths, newrequest.StagedPath))
                    return;

                var hash = await GravitonHelper.GenerateContentHash(newrequest.StagedPath);
                if (string.IsNullOrWhiteSpace(hash))
                    return;

                newrequest.ContentHash = hash;
                newrequest.Shape = isSingleFile ? "SINGLE" : (layout == SaveLayoutTypes.Multi ? "MULTI" : "FOLDER");
                newrequest.Format = "native";
                newrequest.CreatedAt = DateTime.UtcNow;

                File.WriteAllText(Path.Combine(stagingRoot, StagingFileName), JsonSerializer.Serialize(newrequest));
                snapshotRequestsQueue.Enqueue(newrequest);
                queued = true;
            }
            catch (Exception ex)
            {
                _logger.Error($"Failed to stage new snapshot: {ex}");
            }
            finally
            {
                if (!queued)
                    DeleteDirectory(stagingRoot);
            }
        }

        public void DisableSyncQueue()
        {
            _queueCts?.Cancel();
            _queueCts = null;
        }

        public void EnableSyncQueue()
        {
            if (_queueCts != null)
                return;

            _queueCts = new CancellationTokenSource();
            _ = StartPushQueue(_queueCts.Token);
        }

        private async Task StartPushQueue(CancellationToken token)
        {
            int backOffDelay = 0;

            while (!token.IsCancellationRequested)
            {
                try
                {
                    if ((DateTime.UtcNow - lastPush).TotalSeconds > 30 && snapshotRequestsQueue.TryPeek(out var request))
                    {
                        if (await TryPushRequest(request))
                        {
                            backOffDelay = 0;
                        }
                        else
                        {
                            backOffDelay = Math.Min(backOffDelay + 1, 20);
                            await Task.Delay(10000 * backOffDelay, token);
                        }
                    }

                    await Task.Delay(5000, token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    // Keep the request and try again later, a push that already completed returns 'Unchanged'
                    _logger.Error($"Queue loop error, retrying later: {ex}");
                    backOffDelay = Math.Min(backOffDelay + 1, 20);

                    try
                    {
                        await Task.Delay(10000 * backOffDelay, token);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                }
            }
        }

        private async Task<bool> TryPushRequest(SnapshotPushRequest request)
        {
            var rom = _plugin.ImportedGames.FirstOrDefault(x => x.Key == request.RomId).Value;
            var playthrough = rom?.Playthroughs.FirstOrDefault(x => x.LocalID == request.LocalPlaythroughId);

            if (rom == null || playthrough == null || !File.Exists(request.StagedPath))
            {
                _logger.Error($"Cannot push staged snapshot {request.Id}, the game, playthrough or staged file no longer exists");
                ParkRequest(request);
                snapshotRequestsQueue.TryDequeue(out _);
                return true;
            }

            request.ExpectedCurrentId = request.ParentSnapshotId = playthrough.HeldSnapshotId;
            request.ChannelPendingCreate = playthrough.Status == ChannelStatus.PendingCreate;
            request.ChannelId = playthrough.ChannelId;
            request.ChannelLabel = playthrough.Name;

            var result = await _plugin.SaveController!.SyncManager.PushSnapshot(request);

            switch (result)
            {
                case SnapshotPushResult.Success:
                case SnapshotPushResult.Unchanged:
                case SnapshotPushResult.Branched:
                    var stagingRoot = Path.Combine(_generalStagingPath, request.Id.ToString());
                    var copyDir = Path.Combine(_backupPath, request.ChannelId ?? "", playthrough.HeldSnapshotId?.ToString() ?? "-1");

                    Directory.CreateDirectory(copyDir);

                    File.Delete(Path.Combine(stagingRoot, StagingFileName));
                    File.Move(request.StagedPath, Path.Combine(copyDir, Path.GetFileName(request.StagedPath)), true);

                    DeleteDirectory(stagingRoot);
                    snapshotRequestsQueue.TryDequeue(out _);
                    lastPush = DateTime.UtcNow;
                    return true;

                case SnapshotPushResult.Rejected:
                case SnapshotPushResult.ChannelMissing:
                case SnapshotPushResult.HashMismatch:
                    GravitonNotify.Notify("graviton.snapshot.push.failed", $"Failed to push save for {rom.Name} to the server as it was rejected, check log for more details", GravitonSeverity.Error);
                    _logger.Error($"Push Result: {result}\n{JsonSerializer.Serialize(request)}");

                    if (result == SnapshotPushResult.ChannelMissing)
                    {
                        playthrough.Status = ChannelStatus.Deleted;
                        playthrough.IsActive = false;
                        rom.Save();
                    }

                    ParkRequest(request);
                    snapshotRequestsQueue.TryDequeue(out _);
                    return true;

                default:
                    _logger.Warn($"Push of {rom.Name} will be retried later: {result}");
                    return false;
            }
        }

        private void ParkRequest(SnapshotPushRequest request)
        {
            try
            {
                var stagingRoot = Path.Combine(_generalStagingPath, request.Id.ToString());
                var stagingFile = Path.Combine(stagingRoot, StagingFileName);

                if (File.Exists(stagingFile))
                    File.Move(stagingFile, Path.Combine(stagingRoot, ParkedFileName), true);
            }
            catch (Exception ex)
            {
                _logger.Error($"Failed to park request {request.Id}: {ex}");
            }
        }

        private void RestorePendingSnapshots()
        {
            var requests = new List<SnapshotPushRequest>();

            foreach (var file in Directory.GetFiles(_generalStagingPath, StagingFileName, SearchOption.AllDirectories))
            {
                try
                {
                    var request = JsonSerializer.Deserialize<SnapshotPushRequest>(File.ReadAllBytes(file));
                    if (request == null)
                        continue;

                    var rom = _plugin.ImportedGames.FirstOrDefault(x => x.Key == request.RomId).Value;
                    var playthrough = rom?.Playthroughs.FirstOrDefault(x => x.LocalID == request.LocalPlaythroughId);

                    if (playthrough == null)
                    {
                        _logger.Warn($"Parking staged snapshot {request.Id}, its game or playthrough no longer exists");
                        ParkRequest(request);
                        continue;
                    }

                    request.ChannelPendingCreate = playthrough.Status == ChannelStatus.PendingCreate;
                    request.ChannelId = playthrough.ChannelId;
                    request.ChannelLabel = playthrough.Name;

                    requests.Add(request);
                }
                catch (Exception ex)
                {
                    _logger.Error($"Failed to restore {file}: {ex}");
                }
            }

            foreach (var request in requests.OrderBy(x => x.CreatedAt))
            {
                snapshotRequestsQueue.Enqueue(request);
            }
                
        }

        private async Task<bool> TryCopyFilesIntoStagingDirectory(SaveLayoutTypes layout, string savePathRoot, List<string> sourcePaths, string destPath)
        {
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    if (layout == SaveLayoutTypes.Single || layout == SaveLayoutTypes.Card)
                    {
                        var tempPath = destPath + ".tmp";

                        using (var source = new FileStream(sourcePaths[0].Replace(EmulatorMapping.SavePathToken, savePathRoot), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (var dest = File.Create(tempPath))
                        {
                            source.CopyTo(dest);
                        }

                        File.Move(tempPath, destPath, true);
                    }
                    else
                    {
                        await GravitonHelper.PackArchive(savePathRoot, sourcePaths, destPath);
                    }

                    return true;
                }
                catch (Exception ex)
                {
                    _logger.Error($"Failed to copy file to staging directory (attempt {i + 1}): {ex}");
                    await Task.Delay(200);
                }
            }

            return false;
        }

        private void DeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, true);
            }
            catch (Exception ex)
            {
                _logger.Warn($"Failed to delete {path}: {ex.Message}");
            }
        }

    }
}
