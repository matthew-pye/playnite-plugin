using Graviton.Models.Notifications;
using Graviton.Models.ROM;
using Graviton.Models.RomM.Saves;
using Graviton.Models.Saves;
using Graviton.Notifications;

using Playnite;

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
                var newPlaythroughJson = new { rom_file_id = rom.ChannelFileId, label = playthrough.Name, id = playthrough.ChannelId };

                var result = await _romMServer.POSTAsync("/api/channels", newPlaythroughJson);
                if(result != null)
                    return true;

                GravitonNotify.Notify("graviton.update.playthrough.failed", Loc.GetString("UpdatePlaythroughFailed"), GravitonSeverity.Error);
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

                GravitonNotify.Notify("graviton.new.playthrough.failed", Loc.GetString("NewPlaythroughFailed"), GravitonSeverity.Error);
                return false;
            }
            catch (Exception ex)
            {
                _logger.Error($"Failed to create new playthrough: {ex}");
                return false;
            }
        }

        public async Task<bool> DeletePlaythrough(RomMRomLocal rom, PlaythroughLocal playthrough)
        {
            try
            {
                var result = await _romMServer.DELETEAsync($"/api/channels/{playthrough.ChannelId}");
                if (result != null)
                {
                    rom.Playthroughs.Remove(playthrough);
                    rom.Save();
                    return true;
                }
                    

                GravitonNotify.Notify("graviton.delete.playthrough.failed", Loc.GetString("DeletePlaythroughFailed"), GravitonSeverity.Error);
                return false;
            }
            catch (Exception ex)
            {
                _logger.Error($"Failed to create new playthrough: {ex}");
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
                        }
                        else if (romPendingPlaythrough != null)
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
                        }
                        else
                        {
                            var newPlaythrough = new PlaythroughLocal
                            {
                                ChannelId = playthrough.Id,
                                Name = playthrough.Label,
                                Status = ChannelStatus.Available,

                                OwnerName = $"Graviton ({Environment.MachineName})",

                                HeldSnapshotId = null,
                                HeldHash = null,
                                UnresolvedBranchId = null,

                                LastSeenRemoteCurrentId = playthrough.Current?.Id,
                                LastSeenRemoteCurrentCreatedAt = playthrough.Current?.CreatedAt,

                                LastSeenRemoteUpdatedAt = playthrough.UpdatedAt,
                                LastSeenRemoteAt = DateTimeOffset.UtcNow
                            };

                            rom.Playthroughs.Add(newPlaythrough);
                        }
                    }

                    // Set a default active playthrough on refresh based on last update at (Might remove this for more control)
                    if (!rom.Playthroughs.Any(x => x.IsActive))
                    {
                        var playthrough = rom.Playthroughs.OrderByDescending(x => x.LastSeenRemoteUpdatedAt).Where(y => y.Status != ChannelStatus.Deleted).FirstOrDefault();
                        playthrough?.IsActive = true;
                    }

                    // TODO: Check if current save for current playthrough is in sync
                    //if(rom.CurrentSave.)
                    //{
                    //
                    //}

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
                var result = await _romMServer.GETAsync($"/api/snapshots?channel_id={playthrough.ChannelId}&device_id={_plugin.Settings.AccountState.DeviceID}");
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

                var deletedSnapshots = playthrough.Snapshots.Where(x => !snapshots.Any(y => y.Id == x.Id));

                if(deletedSnapshots != null)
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
                        // TODO update already known snapshot
                    }
                    else
                    {
                        LocalSave? save = null;

                        if(snapshot.Save?.Shape == "CARD")
                        {
                            save = new LocalCardSave
                            {
                                Id = snapshot.Save.Id,
                                FileName = snapshot.Save.FileName,
                                FileSize = snapshot.Save.FileSizeBytes,
                                Format = snapshot.Save.Format,
                                Type = SaveLayoutTypes.Card,
                                Hash = snapshot.Save.ContentHash
                            };

                        }
                        else if (snapshot.Save != null)
                        {
                            save = new LocalSave
                            {
                                Id = snapshot.Save.Id,
                                FileName = snapshot.Save.FileName,
                                FileSize = snapshot.Save.FileSizeBytes,
                                Format = snapshot.Save.Format,
                                Type = snapshot.Save.Shape == "SINGLE" ? SaveLayoutTypes.Single : snapshot.Save.Shape == "MULTI" ? SaveLayoutTypes.Multi : SaveLayoutTypes.Folder,
                                Hash = snapshot.Save.ContentHash
                            };
                        }

                        playthrough.Snapshots.Add(new SnapshotLocal
                        {
                            Id = snapshot.Id,
                            ParentId = snapshot.ParentSnapshotId,
                            IsPinned = snapshot.IsPinned,
                            IsPublic = snapshot.IsPublic,
                            IsHardcore = snapshot.IsHardcore,

                            CreatedAt = snapshot.CreatedAt,
                            Save = save

                        });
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

    }
}
