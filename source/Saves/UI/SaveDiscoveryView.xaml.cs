using Graviton.Models;

using System.Collections.ObjectModel;
using System.Windows.Controls;

namespace Graviton.Saves
{
    public partial class SaveDiscoveryView : UserControl
    {
        private GravitonPlugin _plugin { get => GravitonPlugin.Instance; }

        // Save contexts grouped into per mapping contexts
        public ObservableCollection<DiscoveredSavesContext> SaveContexts = new(); // Maybe this shouldn't be owned by the UI

        public EmulatorMapping? SelectedMapping = null;

        public SaveDiscoveryView()
        {
            InitializeComponent();
            DiscoveryList.DataContext = this;
        }

        public async void Load(EmulatorMapping? mapping = null)
        {
            SelectedMapping = mapping;
            await RefreshSaveContexts();
        }

        public async Task RefreshSaveContexts()
        {
            SaveContexts.Clear();

            if (SelectedMapping != null)
            {
                var foundSaves = _plugin.SaveController!.Discoverer.DiscoverLocalSaves(SelectedMapping);

                if(foundSaves?.Count() > 0)
                    SaveContexts.Add(new(SelectedMapping, foundSaves));
            }
            else
            {
                foreach (var mapping in _plugin.Settings.Mappings)
                {
                    var foundSaves = _plugin.SaveController!.Discoverer.DiscoverLocalSaves(mapping);

                    if (foundSaves?.Count() > 0)
                        SaveContexts.Add(new(mapping, foundSaves));
                }
            }
        }

        private void Refresh_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            _ = RefreshSaveContexts();
        }

        private void Accept_Click(object sender, System.Windows.RoutedEventArgs e)
        {
            var saveContext = ((Button)sender).DataContext as DiscoveredSaveContext;

            if(saveContext != null)
                saveContext.ParentRef.TryAcceptSave(saveContext);
        }

        private void ChooseGame_Click(object sender, System.Windows.RoutedEventArgs e)
        {

        }

        private void ChooseGamesCard_Click(object sender, System.Windows.RoutedEventArgs e)
        {

        }
    }
}
