using Graviton.Models.Notifications;
using Graviton.Models.ROM;
using Graviton.Models.RomM.Saves;
using Graviton.Models.Saves;
using Graviton.Notifications;

using Playnite;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace Graviton.Saves
{
    public class SaveSyncManager
    {
        private IGravitonContext _plugin;
        private GravitonLogger _logger;
        private IRomMServer _romMServer;

        internal SaveSyncManager(IGravitonContext plugin, GravitonLogger logger, IRomMServer romMServer)
        {
            _plugin = plugin;
            _logger = logger;
            _romMServer = romMServer;
        }

        public async Task<bool> CreateNewPlaythrough(RomMRomLocal rom, PlaythroughLocal playthrough)
        {
            try
            {
                if(rom.ChannelFileId == null)
                {
                    _logger.Error($"Failed to create update playthrough: Rom has no channel file ID");
                    return false;
                }

                var newPlaythroughJson = new { rom_file_id = rom.ChannelFileId, label = playthrough.Name, id = playthrough.ChannelId };

                var result = await _romMServer.POSTAsync("/api/channels", newPlaythroughJson);
                if(result != null)
                {
                    playthrough.Status = ChannelStatus.Available;
                    return true;
                }
                    

                _logger.Error($"Failed to create update playthrough: Server returned null");
                return false;
            }
            catch (Exception ex)
            {
                _logger.Error($"Failed to create update playthrough: {ex}");
                return false;
            }
        }

        public async Task<bool> UpdatePlaythrough(RomMRomLocal rom, PlaythroughLocal playthrough)
        {
            try
            {
                var updatePlaythroughJson = new { label = playthrough.Name, is_public = playthrough.IsPublic };

                var result = await _romMServer.PATCHAsync($"/api/channels/{playthrough.ChannelId}", updatePlaythroughJson);
                if (result != null)
                    return true;

                _logger.Error($"Failed to update new playthrough: Server returned null");
                return false;
            }
            catch (Exception ex)
            {
                _logger.Error($"Failed to update new playthrough: {ex}");
                return false;
            }
        }

        public async Task<bool> DeletePlaythrough(RomMRomLocal rom, PlaythroughLocal playthrough)
        {
            try
            {
                var result = await _romMServer.RawDELETEAsync($"/api/channels/{playthrough.ChannelId}");
                if (result != null)
                {
                    if(result.Status == HttpStatusCode.NoContent || result.Status == HttpStatusCode.NotFound)
                    {
                        rom.Playthroughs.Remove(playthrough);
                        rom.Save();
                        return true;
                    }
                }


                _logger.Error($"Failed to delete new playthrough: Server returned {result?.Status}");
                return false;
            }
            catch (Exception ex)
            {
                _logger.Error($"Failed to delete new playthrough: {ex}");
                return false;
            }
        }

        public async Task<bool> RefreshPlaythroughs(List<RomMRomLocal> ROMs, bool SaveROMs = true)
        {
            try
            {
                // Return if non of the roms have a set channel file id
                if (!ROMs.Any(x => x.ChannelFileId != null))
                    return true;

                List<RomMChannel> playthroughs = new();
                foreach (var roms in ROMs.Where(x => x.ChannelFileId != null).Distinct().Chunk(96))
                {
                    var urlPath = $"/api/channels?rom_file_id={string.Join("&rom_file_id=", roms.Select(y => y.ChannelFileId))}";
                    var result = await _romMServer.GETAsync(urlPath);

                    if (result == null)
                        return false;

                    var channels = JsonSerializer.Deserialize<List<RomMChannel>>(result);
                    if (channels == null)
                        return false;

                    playthroughs.AddRange(channels);
                }


                foreach (var rom in ROMs)
                {
                    if (rom.ChannelFileId == null)
                        continue;

                    // Check for missing channels on the server
                    var deletedPlaythroughs = rom.Playthroughs.Where(x => !playthroughs.Any(y => y.Id == x.ChannelId));

                    foreach (var playthrough in deletedPlaythroughs)
                    {
                        // Skip channels that are pending to be created
                        if (playthrough.Status == ChannelStatus.PendingCreate)
                            continue;

                        playthrough.Status = ChannelStatus.Deleted;
                        playthrough.IsActive = false;

                        playthrough.LastSeenRemoteCurrentId = null;
                        playthrough.LastSeenRemoteCurrentCreatedAt = null;

                        playthrough.LastSeenRemoteUpdatedAt = null;
                        playthrough.LastSeenRemoteAt = null;
                    }

                    foreach (var playthrough in playthroughs.Where(x => x.RomFileId == rom.ChannelFileId))
                    {

                        var romPlaythrough = rom.Playthroughs.FirstOrDefault(x => x.ChannelId == playthrough.Id);
                        var romPendingPlaythrough = rom.Playthroughs.FirstOrDefault(x => x.Status == ChannelStatus.PendingCreate && x.Name.Equals(playthrough.Label, StringComparison.OrdinalIgnoreCase));

                        if (romPlaythrough != null)
                        {
                            romPlaythrough.Name = playthrough.Label;
                            romPlaythrough.Status = ChannelStatus.Available;
                            romPlaythrough.OwnerName = playthrough.Current?.Device?.Name;

                            romPlaythrough.LastSeenRemoteCurrentId = playthrough.Current?.Id;
                            romPlaythrough.LastSeenRemoteCurrentCreatedAt = playthrough.Current?.CreatedAt;

                            romPlaythrough.LastSeenRemoteUpdatedAt = playthrough.UpdatedAt;
                            romPlaythrough.LastSeenRemoteAt = DateTimeOffset.UtcNow;

                            await GetSnapshots(romPlaythrough);

                            romPlaythrough.CurrentSnapshot?.IsCurrent = false;
                            romPlaythrough.Snapshots.FirstOrDefault(x => x.Id == playthrough.CurrentSnapshotId)?.IsCurrent = true;
                        }
                        else if (romPendingPlaythrough != null) // Playthrough from server with the same name as a local pending creation playthrough
                        {
                            // TODO add update for pending push to use the new channel id 

                            romPendingPlaythrough.ChannelId = playthrough.Id;
                            romPendingPlaythrough.Name = playthrough.Label;
                            romPendingPlaythrough.Status = ChannelStatus.Available;

                            romPendingPlaythrough.OwnerName = playthrough.Current?.Device?.Name;

                            romPendingPlaythrough.LastSeenRemoteCurrentId = playthrough.Current?.Id;
                            romPendingPlaythrough.LastSeenRemoteCurrentCreatedAt = playthrough.Current?.CreatedAt;

                            romPendingPlaythrough.LastSeenRemoteUpdatedAt = playthrough.UpdatedAt;
                            romPendingPlaythrough.LastSeenRemoteAt = DateTimeOffset.UtcNow;

                            await GetSnapshots(romPendingPlaythrough);

                            romPendingPlaythrough.CurrentSnapshot?.IsCurrent = false;
                            romPendingPlaythrough.Snapshots.FirstOrDefault(x => x.Id == playthrough.CurrentSnapshotId)?.IsCurrent = true;
                        }
                        else // New unknown playthrough from server
                        {
                            var newPlaythrough = new PlaythroughLocal
                            {
                                ChannelId = playthrough.Id,
                                Name = playthrough.Label,
                                Status = ChannelStatus.Available,

                                OwnerName = playthrough.Current?.Device?.Name,

                                HeldSnapshotId = null,
                                HeldHash = null,

                                LastSeenRemoteCurrentId = playthrough.Current?.Id,
                                LastSeenRemoteCurrentCreatedAt = playthrough.Current?.CreatedAt,

                                LastSeenRemoteUpdatedAt = playthrough.UpdatedAt,
                                LastSeenRemoteAt = DateTimeOffset.UtcNow
                            };

                            rom.Playthroughs.Add(newPlaythrough);

                            await GetSnapshots(newPlaythrough);

                            newPlaythrough.CurrentSnapshot?.IsCurrent = false;
                            newPlaythrough.Snapshots.FirstOrDefault(x => x.Id == playthrough.CurrentSnapshotId)?.IsCurrent = true;
                        }
                    }

                    // Set a default active playthrough on refresh based on last update at (Might remove this for more control)
                    if (!rom.Playthroughs.Any(x => x.IsActive))
                    {
                        var playthrough = rom.Playthroughs.OrderByDescending(x => x.LastSeenRemoteUpdatedAt).Where(y => y.Status != ChannelStatus.Deleted).FirstOrDefault();
                        playthrough?.IsActive = true;
                    }

                    // TODO: Check if current save for current playthrough is in sync
                    if(rom.ActivePlaythrough?.HeldSnapshotId != rom.ActivePlaythrough?.CurrentSnapshot?.Id)
                    {
                        
                    }

                    if (SaveROMs)
                        rom.Save();
                }

                return true;
            }
            catch (Exception ex)
            {
                _logger.Error($"Failed to refresh playthroughs: {ex}");
                return false;
            }
        }


        public async Task<bool> GetSnapshots(PlaythroughLocal playthrough)
        {
            try
            {
                var result = await _romMServer.GETAsync($"/api/snapshots?channel_id={playthrough.ChannelId}");
                if (result == null)
                {
                    GravitonNotify.Notify("graviton.get.snapshots.failed", Loc.GetString("GetSnapshotsFailed"), GravitonSeverity.Error);
                    return false;
                }

                var snapshots = JsonSerializer.Deserialize<List<RomMSnapshot>>(result);
                if (snapshots == null)
                {
                    GravitonNotify.Notify("graviton.get.snapshots.failed", Loc.GetString("GetSnapshotsFailedDeseralize"), GravitonSeverity.Error);
                    return false;
                }

                var deletedSnapshots = playthrough.Snapshots.Where(x => !snapshots.Any(y => y.Id == x.Id)).ToList();

                if(deletedSnapshots.Count > 0)
                {
                    foreach(var snapshot in deletedSnapshots)
                    {
                        if (snapshot.Id == playthrough.HeldSnapshotId)
                            continue;

                        playthrough.Snapshots.Remove(snapshot);
                    }
                }

                foreach (var snapshot in snapshots)
                {
                    var playthroughSnapshot = playthrough.Snapshots.FirstOrDefault(x => x.Id == snapshot.Id);

                    if (playthroughSnapshot != null)
                    {
                        playthroughSnapshot.Update(snapshot);
                    }
                    else
                    {
                        playthrough.Snapshots.Add(SnapshotLocal.Build(snapshot));
                    }
                }

                return true;       
            }
            catch (Exception ex)
            {
                _logger.Error($"Failed to get snapshots for channel {playthrough.ChannelId}: {ex}");
                return false;
            }
        }

        public async Task<(string path, string hash)?> TryPullCardSnapshot(SnapshotLocal snapshot)
        {
            // TODO: Add card save downloading
            return null;
        }

        public async Task<(string path, string hash)?> TryPullSnapshot(SnapshotLocal snapshot)
        {
            if(string.IsNullOrWhiteSpace(snapshot.SaveDownloadURL))
            {
                _logger.Error("");
                return null;
            }

            var fullDownloadURL = $"{snapshot.SaveDownloadURL}&device_id={_plugin.Settings.AccountState.DeviceID}&optimistic=false";

            // FIXME: This should probably check to see if the folder already exists and should keep creating a new guid until one doesn't collide
            //        but can be added later as the likly hood of guid crash is very low
            var temppath = Path.Combine(_plugin.PluginDataPath, "temp", Guid.NewGuid().ToString());
            Directory.CreateDirectory(temppath);

            RawClientResponse? response = null;

            // Retry loop
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    response = null;

                    // Backoff delay on retry
                    if (i != 0)
                        await Task.Delay(i * 200);

                    response = await _romMServer.RawGETAsync(fullDownloadURL);

                    if (response == null)
                        throw new Exception("Null response from the server (Timed out?)");

                    if(response.Status != HttpStatusCode.OK)
                    {
                        // TODO download save into temp path

                        string? contentHash = await GravitonHelper.GenerateContentHash(temppath);
                        if (string.IsNullOrWhiteSpace(contentHash))
                            throw new Exception("Couldn't generate hash for downloaded save!");

                        var downloadedData = new { device_id = _plugin.Settings.AccountState.DeviceID, content_hash = contentHash };
                        
                        await _romMServer.PUTAsync($"/api/saves/{snapshot.SaveID}/downloaded", downloadedData);

                        return (temppath, contentHash);
                    }

                }
                catch (Exception ex)
                {
                    _logger.Error($"Failed to pull the snapshot from the server: {ex}");
                }
            }

            Directory.Delete(temppath, true);
            return null;
        }

        public async Task<SnapshotPushResult> PushSnapshot(SnapshotPushRequest request)
        {
            var rom = _plugin.ImportedGames.FirstOrDefault(x => x.Key == request.RomId).Value;
            if (rom == null || rom.ChannelFileId == null)
                return SnapshotPushResult.Failed;

            var playthrough = rom.Playthroughs.FirstOrDefault(x => x.ChannelId == request.ChannelId);
            if (playthrough == null)
                return SnapshotPushResult.Failed;

            var mapping = _plugin.Settings.Mappings.FirstOrDefault(x => x.MappingId == rom.MappingID);
            if (mapping == null)
                return SnapshotPushResult.Failed;

            if (!File.Exists(request.StagedPath))
            {
                _logger.Error($"Cannot send new snapshot: File not found ({request.StagedPath})");
                return SnapshotPushResult.Failed;
            }

            RawClientResponse? response = null;

            // Retry loop
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    response = null;

                    // Backoff delay on retry
                    if (i != 0)
                        await Task.Delay(i*200);

                    using (var pushContent = new MultipartFormDataContent())
                    {
                        var mainfest = new SnapshotManifest
                        {
                            RomFileId = rom.ChannelFileId.Value,
                            ChannelId = request.ChannelId,
                            Label = request.ChannelPendingCreate ? request.ChannelLabel : null,

                            ExpectedCurrentId = request.ExpectedCurrentId,
                            ParentSnapshotId = request.ParentSnapshotId,

                            Emulator = mapping.EmulatorSaveName,
                            Core = mapping.CoreSaveName,

                            Save = new ManifestSave
                            {
                                Hash = request.ContentHash,
                                Shape = request.Shape,
                                Format = request.Format
                            }
                        };

                        pushContent.Add(new StringContent(JsonSerializer.Serialize(mainfest), Encoding.UTF8), "manifest");

                        pushContent.Add(new StreamContent(File.OpenRead(request.StagedPath)), "save", Path.GetFileName(request.StagedPath));

                        if (!string.IsNullOrEmpty(request.ScreenshotPath) && File.Exists(request.ScreenshotPath))
                        {
                            var screenshotData = File.ReadAllBytes(request.ScreenshotPath);
                            pushContent.Add(new ByteArrayContent(screenshotData), "save_screenshot", Path.GetFileName(request.ScreenshotPath));
                        }

                        response = await _romMServer.RawPOSTAsync($"/api/snapshots?device_id={_plugin.Settings.AccountState.DeviceID}", pushContent);
                        if (response == null)
                            throw new Exception("Server responded with null");


                        if (response.Status == HttpStatusCode.OK || response.Status == HttpStatusCode.Created || response.Status == HttpStatusCode.Conflict)
                        {
                            return await SavePushResponse(rom, playthrough, response, request.ContentHash);
                        }
                        else if (response.Status == HttpStatusCode.BadRequest)
                        {
                            _logger.Error($"Failed to push snapshot to server: Server responded with '400 Bad Request' - {await response.Content.ReadAsStringAsync()}");
                            return SnapshotPushResult.Rejected;
                        }
                        else if (response.Status == HttpStatusCode.Forbidden || response.Status == HttpStatusCode.Unauthorized)
                        {
                            _logger.Error($"Failed to push snapshot to server: Server responded with '{response.Status}' - Check server connection or auth details");
                            return SnapshotPushResult.Failed;
                        }
                        else if (response.Status == HttpStatusCode.NotFound || response.Status == HttpStatusCode.UnprocessableContent || response.Status == HttpStatusCode.RequestEntityTooLarge)
                        {
                            var detail = await response.Content.ReadAsStringAsync();

                            _logger.Error($"Failed to push snapshot to server: Server rejected with '{response.Status}'\n{detail}");

                            if (detail.Contains("a new channel needs a label"))
                                return SnapshotPushResult.ChannelMissing;

                            return SnapshotPushResult.Rejected;
                        }
                        else if (((int)response.Status >= 500 && (int)response.Status < 600) || response.Status == HttpStatusCode.RequestTimeout || response.Status == HttpStatusCode.TooManyRequests)
                        {
                            throw new Exception($"Server responded with '{response.Status}' - Try {i}: Retrying!");
                        }
                        else
                        {
                            _logger.Error($"Failed to push snapshot to server: Server responded with '{response.Status}'");
                            return SnapshotPushResult.ServerError;
                        }
                            
                    }
                }
                catch (Exception ex)
                {
                    _logger.Error($"Failed to push the snapshot to the server: {ex}");
                }
            }

            if (response == null)
                return SnapshotPushResult.ServerOffline;

            return SnapshotPushResult.ServerError; 
        }

        private async Task<SnapshotPushResult> SavePushResponse(RomMRomLocal rom, PlaythroughLocal playthrough, RawClientResponse response, string contentHash)
        {
            try
            {
                if (response.Status == HttpStatusCode.OK || response.Status == HttpStatusCode.Created)
                {
                    var responseContent = await response.Content.ReadAsStringAsync();

                    var result = JsonSerializer.Deserialize<RomMSnapshot>(responseContent);
                    if (result == null)
                        throw new Exception($"Failed to deserialize server response - {responseContent}");

                    playthrough.CurrentSnapshot?.IsCurrent = false;

                    var snapshot = playthrough.Snapshots.FirstOrDefault(x => x.Id == result.Id);

                    if (snapshot == null)
                    {
                        snapshot = SnapshotLocal.Build(result!);
                        playthrough.Snapshots.Add(snapshot);
                    }
                    else
                    {
                        snapshot.Update(result);
                    }

                    snapshot.IsCurrent = true;

                    playthrough.ChannelId = result.ChannelId;
                    playthrough.HeldSnapshotId = snapshot.Id;
                    playthrough.HeldHash = contentHash;
                    playthrough.Status = ChannelStatus.Available;

                    rom.Save();

                    if (response.Status == HttpStatusCode.OK)
                        return SnapshotPushResult.Unchanged;

                    return SnapshotPushResult.Success;

                }
                else if (response.Status == HttpStatusCode.Conflict)
                {
                    var responseContent = await response.Content.ReadAsStringAsync();

                    var result = JsonSerializer.Deserialize<RomMSnapshotConflict>(responseContent);
                    if (result == null)
                        throw new Exception($"Failed to deserialize server response - {responseContent}");

                    if (result.HardcoreDowngrade ?? false)
                    {
                        _logger.Warn("Server returned hardcore downgrade, skipping snapshot changes");
                        return SnapshotPushResult.Rejected;
                    }

                    _logger.Warn($"A branch was created for {playthrough.Name} - {rom.Name} - Reason: {result.Reason}");

                    playthrough.CurrentSnapshot?.IsCurrent = false;

                    var currentSnapshot = playthrough.Snapshots.FirstOrDefault(x => x.Id == result.Current?.Id);
                    var branchSnapshot = playthrough.Snapshots.FirstOrDefault(x => x.Id == result.Branch?.Id);

                    if (result.Current != null)
                    {
                        if (currentSnapshot != null)
                        {
                            currentSnapshot.Update(result.Current);
                            currentSnapshot.IsCurrent = true;
                        }
                        else
                        {
                            currentSnapshot = SnapshotLocal.Build(result.Current);
                            currentSnapshot.IsCurrent = true;

                            playthrough.Snapshots.Add(currentSnapshot);
                        }

                        playthrough.ChannelId = result.Current.ChannelId;
                    }

                    if (result.Branch != null)
                    {
                        if (branchSnapshot != null)
                        {
                            branchSnapshot.Update(result.Branch);
                            branchSnapshot.IsCurrent = false;
                        }
                        else
                        {
                            branchSnapshot = SnapshotLocal.Build(result.Branch);
                            branchSnapshot.IsCurrent = false;

                            playthrough.Snapshots.Add(branchSnapshot);
                        }

                        playthrough.HeldSnapshotId = branchSnapshot.Id;
                        playthrough.HeldHash = contentHash;
                    }

                    playthrough.Status = ChannelStatus.Available;

                    rom.Save();
                    return SnapshotPushResult.Branched;
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"Failed to store result - {ex}");
                return SnapshotPushResult.LocalStoreFailed;
            }

            return SnapshotPushResult.LocalStoreFailed;
        }
    }
}
