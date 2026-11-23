using Graviton.Notifications;

using System.IO;

namespace Graviton.Saves
{
    public class SaveFileManager
    {
        private IGravitonContext _plugin;
        private GravitonLogger _logger;

        private string _backupPath;

        internal SaveFileManager(IGravitonContext plugin, GravitonLogger logger) 
        {
            _plugin = plugin;
            _logger = logger;

            _backupPath = Path.Combine(plugin.PluginDataPath, "Backup");

            if (!Directory.Exists(_backupPath))
                Directory.CreateDirectory(_backupPath);


        }


    }
}
