using Graviton.Models.ROM;
using Graviton.Models.Saves;

using Playnite;

using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Graviton.Saves
{
    public partial class AcceptSaveView : UserControl
    {
        private GravitonPlugin _plugin { get => GravitonPlugin.Instance; }

        public DiscoveredSaveContext Context { get; set; }

        public bool Cancelled = true;

        public RomMRomLocal? ROMCopy { get; set; }

        public AcceptSaveView(DiscoveredSaveContext context)
        {
            Context = context;

            InitializeComponent();

            ROMCopy = JsonSerializer.Deserialize<RomMRomLocal>(JsonSerializer.Serialize(Context.DiscoveredSave.Candidates[0].Rom));
            View.DataContext = ROMCopy;
        }

        private async void RefreshPlaythroughs_Click(object sender, RoutedEventArgs e)
        {
            if (ROMCopy == null)
                return;

            PlaythroughsList.Visibility = Visibility.Collapsed;
            RefreshPlaythroughsProgress.Visibility = Visibility.Visible;

            await GravitonPlugin.Instance.SaveController!.SyncManager.RefreshPlaythroughs(new List<RomMRomLocal> { ROMCopy }, false);

            RefreshPlaythroughsProgress.Visibility = Visibility.Collapsed;
            PlaythroughsList.Visibility = Visibility.Visible;    
        }

        private async void AddNewPlaythrough_Click(object sender, RoutedEventArgs e)
        {
            if (ROMCopy == null)
                return;

            bool NameResolved = false;

            while (!NameResolved)
            {
                var result = await GravitonPlugin.PlayniteApi.Dialogs.SelectStringAsync("", Loc.GetString("PlaythroughNameBox"), "default");

                if (result.Result)
                {
                    if(string.IsNullOrWhiteSpace(result.SelectedString))
                    {
                        await GravitonPlugin.PlayniteApi.Dialogs.ShowErrorMessageAsync(Loc.GetString("NameIsNullOrEmptyError"));
                    }
                    else if(result.SelectedString.Trim().Length > 255)
                    {
                        await GravitonPlugin.PlayniteApi.Dialogs.ShowErrorMessageAsync(Loc.GetString("NameIsNullOrEmptyError"));
                    }
                    else
                    {
                        foreach (var playthrough in ROMCopy.Playthroughs)
                        {
                            playthrough.IsActive = false;
                        }

                        var newPlaythrough = new PlaythroughLocal();
                        newPlaythrough.Name = result.SelectedString.Trim();
                        newPlaythrough.IsActive = true;
                        newPlaythrough.OwnerName = $"Graviton ({Environment.MachineName})";

                        ROMCopy.Playthroughs.Add(newPlaythrough);

                        NameResolved = true;
                    }   
                }
                else
                {
                    // Cancelled
                    NameResolved = true;
                }
            };
        }

        private void Accept_Click(object sender, RoutedEventArgs e)
        {  
            Cancelled = false;
            Window.GetWindow(this)?.Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            Window.GetWindow(this)?.Close();
        }

    }
}