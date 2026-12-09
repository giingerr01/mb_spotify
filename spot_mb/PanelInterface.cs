using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Net;
using System.Collections.Generic;

namespace MusicBeePlugin
{

    public partial class Plugin
    {
        private MusicBeeApiInterface mbApiInterface;
        private PluginInfo about = new PluginInfo();
        private Control panel;
        public int panelHeight;
        private static string _searchTerm, _path, _legacyTokenPath;
        private static string _clientIdPath;
        private static bool _authInProgress = false; // guards against triggering SpotifyWebAuth() twice
        private static bool _libraryActionInProgress = false;
        private static bool _panelDisposed = false;
        Font largeBold, mediumRegular, largeRegular, smallRegular, smallBold, iconFont;
        private float _dpiScale = 1.0f;

        public PluginInfo Initialise(IntPtr apiInterfacePtr)
        {
            mbApiInterface = new MusicBeeApiInterface();
            mbApiInterface.Initialise(apiInterfacePtr);
            about.PluginInfoVersion = PluginInfoVersion;
            about.Name = "mb_Spotify_Plugin";
            about.Description = "This plugin integrates Spotify with MusicBee.";
            about.Author = "giingerr01";
            about.TargetApplication = "Spotify Plugin";
            about.Type = PluginType.PanelView;
            about.VersionMajor = 4;
            about.VersionMinor = 1;
            about.Revision = 1;
            about.MinInterfaceVersion = MinInterfaceVersion;
            about.MinApiRevision = MinApiRevision;
            about.ReceiveNotifications = (ReceiveNotificationFlags.PlayerEvents | ReceiveNotificationFlags.TagEvents);
            about.ConfigurationPanelHeight = 0;

            // Tokens are now stored encrypted (DPAPI) in token.dat. token.xml was the old plain-text JSON file;
            // it is migrated and deleted the first time the token is loaded.
            _path = mbApiInterface.Setting_GetPersistentStoragePath() + "token.dat";
            _legacyTokenPath = mbApiInterface.Setting_GetPersistentStoragePath() + "token.xml";
            _clientIdPath = mbApiInterface.Setting_GetPersistentStoragePath() + "clientid.txt";

            // Each user needs their own Spotify Client ID now (see ClientIdSetupForm) -
            // load whatever was saved from a previous run, if any.
            _clientID = LoadClientId();

            return about;
        }

        private string LoadClientId()
        {
            try
            {
                if (File.Exists(_clientIdPath))
                {
                    var saved = File.ReadAllText(_clientIdPath).Trim();
                    return string.IsNullOrWhiteSpace(saved) ? null : saved;
                }
            }
            catch (Exception e)
            {
                MessageBox.Show("Error reading saved Client ID:\n" + e.Message, "Spotify Plugin Error");
            }
            return null;
        }

        private void SaveClientId(string clientId)
        {
            try
            {
                File.WriteAllText(_clientIdPath, clientId.Trim());
            }
            catch (Exception e)
            {
                MessageBox.Show("Error saving Client ID:\n" + e.Message, "Spotify Plugin Error");
            }
        }

        public int OnDockablePanelCreated(Control panel)
        {
            if (panel == null)
            {
                return 0;
            }

            using (Graphics graphics = panel.CreateGraphics())
            {
                _dpiScale = graphics.DpiX / 96.0f;
            }

            if (_dpiScale <= 0)
            {
                _dpiScale = 1.0f;
            }

            DisposePanelFonts();
            largeBold = new Font(panel.Font.FontFamily, 9.0f * _dpiScale, FontStyle.Bold);
            mediumRegular = new Font(panel.Font.FontFamily, 12.0f * _dpiScale);
            largeRegular = new Font(panel.Font.FontFamily, 14.0f * _dpiScale);
            smallRegular = new Font(panel.Font.FontFamily, 8.0f * _dpiScale);
            smallBold = new Font(panel.Font.FontFamily, 8.0f * _dpiScale, FontStyle.Bold);
            iconFont = new Font("Segoe UI Symbol", 14.0f * _dpiScale);

            panel.Paint += DrawPanel;
            panel.Click += PanelClick;

            this.panel = panel;
            _panelDisposed = false;
            panelHeight = Math.Max(145, Convert.ToInt32(145 * _dpiScale));

            if (!string.IsNullOrWhiteSpace(_clientID) && !_authInProgress)
            {
                panel.BeginInvoke((Action)(() => _ = SpotifyWebAuth()));
            }

            return panelHeight;

        }

        public string Truncate(string text, Font font)
        {

            if (TextRenderer.MeasureText(text + "...", font).Width < panel.Width)
            {
                return text;
            }
            else
            {
                int i = text.Length;
                while (TextRenderer.MeasureText(text + "...", font).Width > panel.Width)
                {
                    text = text.Substring(0, --i);
                    if (i == 0) break;
                }

                return text = text + "...";
            }

        }

        private void DrawPanel(object sender, PaintEventArgs e)
        {

            var bg = panel.BackColor;
            var text1 = panel.ForeColor;
            var text2 = text1;
            var highlight = Color.FromArgb(2021216);
            e.Graphics.Clear(bg);
            panel.Cursor = Cursors.Hand;

            if (_authInProgress || _libraryActionInProgress)
            {
                TextRenderer.DrawText(e.Graphics, "Working...", largeRegular, new Point(5, 70), text1);
                return;
            }

            if (_auth == 1 && _trackSearchError)
            {
                TextRenderer.DrawText(e.Graphics, "Spotify unavailable.\nPlease try again.", mediumRegular, new Point(5, 70), text1);
            }
            else if (_auth == 1 && _trackMissing != 1)
            {
                if (_playlistSliderOpen)
                {
                    DrawPlaylistSliderPanel(e.Graphics);
                }
                else
                {
                    DrawPlaylistWidget(e.Graphics);

                    TextRenderer.DrawText(e.Graphics, _title, largeBold, new Point(5, 10), text1);

                    TextRenderer.DrawText(e.Graphics, _artist, smallRegular, new Point(5, 30), text1);

                    TextRenderer.DrawText(e.Graphics, _album, smallRegular, new Point(5, 50), text1);


                    if (!string.IsNullOrWhiteSpace(_imageURL))
                    {
                        var cachedImage = GetCachedArtwork(_imageURL);
                        if (cachedImage != null)
                        {
                            try
                            {
                                e.Graphics.DrawImage(cachedImage, new Point(10, 80));
                            }
                            catch (Exception ex)
                            {
                                mbApiInterface.MB_Trace("DrawPanel (artwork) failed: " + ex.GetType().Name + " - " + ex.Message);
                            }
                        }
                    }

                    if (!_trackLIBKnown)
                    {
                        TextRenderer.DrawText(e.Graphics, "Status unavailable", smallRegular, new Point(80, 85), text1);
                    }
                    else if (_trackLIB)
                    {
                        TextRenderer.DrawText(e.Graphics, "♥︎ Saved Track", smallBold, new Point(80, 85), text1);
                    }
                    else
                    {
                        TextRenderer.DrawText(e.Graphics, "♡ Save Track", smallRegular, new Point(80, 85), text1);
                    }

                    if (!_albumLIBKnown)
                    {
                        TextRenderer.DrawText(e.Graphics, "Status unavailable", smallRegular, new Point(80, 105), text1);
                    }
                    else if (_albumLIB)
                    {
                        TextRenderer.DrawText(e.Graphics, "♥︎ Saved Album", smallBold, new Point(80, 105), text1);
                    }
                    else
                    {
                        TextRenderer.DrawText(e.Graphics, "♡ Save Album", smallRegular, new Point(80, 105), text1);
                    }

                    if (!_artistLIBKnown)
                    {
                        TextRenderer.DrawText(e.Graphics, "Status unavailable", smallRegular, new Point(80, 125), text1);
                    }
                    else if (_artistLIB)
                    {
                        TextRenderer.DrawText(e.Graphics, "+ Following..", smallBold, new Point(80, 125), text1);
                    }
                    else
                    {
                        TextRenderer.DrawText(e.Graphics, "᛭ Follow Artist", smallRegular, new Point(80, 125), text1);
                    }
                }  // Close else block
            }
            else if (_auth == 1 && _trackMissing == 1)
            {
                TextRenderer.DrawText(e.Graphics, "No Track Found!", mediumRegular, new Point(5, 70), text1);
            }
            else if (_auth == 0)
            {
                if (string.IsNullOrWhiteSpace(_clientID))
                {
                    TextRenderer.DrawText(e.Graphics, "Please Click Here to \nSet Up Your Spotify App.", largeRegular, new Point(4, 50), text1);
                }
                else
                {
                    TextRenderer.DrawText(e.Graphics, "Please Click Here to \nAuthenticate Spotify.", largeRegular, new Point(4, 50), text1);
                }
            }

        }

        public List<ToolStripItem> GetMenuItems()
        {
            List<ToolStripItem> list = new List<ToolStripItem>();

            ToolStripMenuItem setup = new ToolStripMenuItem("Set Up Spotify App...");
            setup.Click += (s, e) => Configure(IntPtr.Zero);
            list.Add(setup);

            ToolStripMenuItem reAuth = new ToolStripMenuItem("Re-authenticate");
            reAuth.Click += reAuthSpotify;
            list.Add(reAuth);

            return list;
        }

        public void reAuthSpotify(object sender, EventArgs e)
        {
            DeleteSavedToken();
            _auth = 0;
            _codeExchanged = false;

            if (string.IsNullOrWhiteSpace(_clientID))
            {
                Configure(IntPtr.Zero);
            }
            else if (!_authInProgress)
            {
                _ = SpotifyWebAuth();
            }

            mbApiInterface.MB_RefreshPanels();
            panel.Invalidate();
        }

        public bool Configure(IntPtr panelHandle)
        {
            using (var form = new ClientIdSetupForm(_clientID))
            {
                if (form.ShowDialog() == DialogResult.OK)
                {
                    var newClientId = form.ClientId;

                    if (!string.IsNullOrWhiteSpace(newClientId) && newClientId != _clientID)
                    {
                        _clientID = newClientId;
                        SaveClientId(_clientID);

                        DeleteSavedToken();
                        _auth = 0;
                        _codeExchanged = false;
                        _spotify = null;
                        _trackMissing = 1;

                        mbApiInterface.MB_RefreshPanels();
                        panel?.Invalidate();
                    }
                }
            }

            return true;
        }

        private void PanelClick(object sender, EventArgs e)
        {


            MouseEventArgs me = (MouseEventArgs)e;
            if (_auth == 0 && me.Button == System.Windows.Forms.MouseButtons.Left)
            {
                if (string.IsNullOrWhiteSpace(_clientID))
                {
                    Configure(IntPtr.Zero);
                }
                else if (!_authInProgress)
                {
                    _ = SpotifyWebAuth();
                }
                _trackMissing = 1;

                panel.Invalidate();

            }
            else if (_auth == 1 && me.Button == System.Windows.Forms.MouseButtons.Left)
            {


                Point clickPoint = panel.PointToClient(Cursor.Position);

                // Handle slider panel clicks if slider is open
                if (_playlistSliderOpen)
                {
                    if (HandlePlaylistSliderClick(clickPoint))
                    {
                        panel.Invalidate();
                        return;
                    }
                }

                // Otherwise handle regular widget clicks
                if (HandlePlaylistWidgetClick(clickPoint))
                {
                    panel.Invalidate();
                    return;
                }

                Point point = panel.PointToClient(Cursor.Position);
                float currentPosX = point.X;
                float currentPosY = point.Y;


                if (point.X > 80 && point.X < this.panel.Width && point.Y < 140 && point.Y > 130)
                {
                    if (!_artistLIBKnown) { }
                    else if (_artistLIB)
                    {
                        _ = UnfollowArtist();
                    }
                    else
                    {
                        _ = FollowArtist();
                    }
                }
                else if (point.X > 80 && point.X < this.panel.Width && point.Y < 120 && point.Y > 110)
                {
                    if (!_albumLIBKnown) { }
                    else if (_albumLIB)
                    {
                        _ = RemoveAlbum();
                    }
                    else
                    {
                        _ = SaveAlbum();
                    }

                }
                else if (point.X > 80 && point.X < this.panel.Width && point.Y < 100 && point.Y > 90)
                {
                    if (!_trackLIBKnown) { }
                    else if (_trackLIB)
                    {
                        _ = RemoveTrack();
                    }
                    else
                    {
                        _ = SaveTrack();
                    }

                }

            }

        }

        public async void ReceiveNotification(string sourceFileUrl, NotificationType type)
        {
            if (panel == null || panel.IsDisposed || _panelDisposed)
            {
                return;
            }

            try
            {
                switch (type)
                {

                    case NotificationType.TrackChanged:

                        _num = 0;

                        string title = mbApiInterface.NowPlaying_GetFileTag(MetaDataType.TrackTitle);

                        string artist = mbApiInterface.NowPlaying_GetFileTag(MetaDataType.Artist);

                        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist))
                        {
                            _trackMissing = 1;
                            _trackSearchError = false;
                            _trackLIBKnown = _albumLIBKnown = _artistLIBKnown = false;
                            RefreshPanelUi();
                            return;
                        }

                        string newSearchTerm = title + " " + artist;

                        // avoids the extra API traffic entirely.
                        if (newSearchTerm == _searchTerm && _trackMissing == 0 && !_trackSearchError)
                        {
                            return;
                        }

                        _searchTerm = newSearchTerm;
                        _trackMissing = 0;

                        if (_auth == 1)
                        {
                            await TrackSearch();
                            RefreshPanelUi();
                        }

                        RefreshPanelUi();
                        break;
                }
            }
            catch (Exception ex)
            {
                mbApiInterface.MB_Trace("ReceiveNotification failed: " + ex.GetType().Name + " - " + ex.Message);
                RefreshPanelUi();
            }
        }

        private void Dispose(bool disposing)
        {
            if (disposing)
            {
                _panelDisposed = true;
                if (panel != null)
                {
                    panel.Paint -= DrawPanel;
                    panel.Click -= PanelClick;
                }

                DisposePanelFonts();
            }
        }

        private void DisposePanelFonts()
        {
            largeBold?.Dispose();
            mediumRegular?.Dispose();
            largeRegular?.Dispose();
            iconFont?.Dispose();
            smallRegular?.Dispose();
            smallBold?.Dispose();
            largeBold = mediumRegular = largeRegular = smallRegular = smallBold = iconFont = null;
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }


        public void SaveSettings()
        {
        }

        public void Close(PluginCloseReason reason)
        {
            ClearArtworkCache();
            Dispose();
        }

        public void Uninstall()
        {
        }

    }

}