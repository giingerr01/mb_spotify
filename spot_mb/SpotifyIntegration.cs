using SpotifyAPI.Web;
using System.Windows.Forms;
using SpotifyAPI.Web.Auth;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System.Net.Http;
using System.Drawing;
using Newtonsoft.Json;
using System.Linq.Expressions;

namespace MusicBeePlugin
{
    public partial class Plugin
    {
        private static SpotifyClient _spotify;
        private static bool _codeExchanged = false;
        private static int _auth, _num, _trackMissing = 0;
        private static bool _trackLIB, _albumLIB, _artistLIB = false;
        private static bool _trackLIBKnown, _albumLIBKnown, _artistLIBKnown = false;
        private static bool _trackSearchError = false;
        private static string _title, _album, _artist, _trackID, _albumID, _artistID, _imageURL;
        private static string _clientID;
        private static long _searchGeneration = 0;
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SearchResponse> _searchCache =
            new System.Collections.Concurrent.ConcurrentDictionary<string, SearchResponse>(StringComparer.OrdinalIgnoreCase);
        private const int MaxSearchCacheEntries = 200;

        private static string _cachedArtworkUrl;
        private static Bitmap _cachedArtwork;
        private static readonly object _artworkLock = new object();
        private static readonly HttpClient _artworkHttpClient = new HttpClient();

        private static string NormalizeTrackText(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            var normalized = new string(value
                .ToLowerInvariant()
                .Select(character => char.IsLetterOrDigit(character) ? character : ' ')
                .ToArray());

            return string.Join(" ", normalized.Split(
                new[] { ' ' },
                StringSplitOptions.RemoveEmptyEntries));
        }

        private static int TrackMatchScore(FullTrack candidate, string expectedTitle, string expectedArtist)
        {
            if (candidate == null)
            {
                return int.MinValue;
            }

            string candidateTitle = NormalizeTrackText(candidate.Name);
            string candidateArtists = NormalizeTrackText(
                candidate.Artists == null
                    ? string.Empty
                    : string.Join(" ", candidate.Artists.Select(candidateArtist => candidateArtist.Name)));
            string title = NormalizeTrackText(expectedTitle);
            string normalizedArtist = NormalizeTrackText(expectedArtist);

            int score = 0;
            if (!string.IsNullOrEmpty(title))
            {
                if (candidateTitle == title)
                {
                    score += 100;
                }
                else if (candidateTitle.Contains(title) || title.Contains(candidateTitle))
                {
                    score += 70;
                }
                else
                {
                    int titleDistance = LevenshteinDistance(candidateTitle, title);
                    int titleMaxLength = Math.Max(candidateTitle.Length, title.Length);
                    if (titleMaxLength > 0)
                    {
                        score += (int)(30 * (1.0 - ((double)titleDistance / titleMaxLength)));
                    }
                }
            }

            if (!string.IsNullOrEmpty(normalizedArtist))
            {
                if (candidateArtists == normalizedArtist)
                {
                    score += 100;
                }
                else if (candidateArtists.Contains(normalizedArtist) || normalizedArtist.Contains(candidateArtists))
                {
                    score += 70;
                }
                else
                {
                    foreach (string expectedArtistName in normalizedArtist.Split(
                        new[] { " " },
                        StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (candidateArtists.Contains(expectedArtistName))
                        {
                            score += 8;
                        }
                    }
                }
            }

            string candidateName = candidate.Name == null ? string.Empty : candidate.Name.ToLowerInvariant();
            string expectedName = (expectedTitle ?? string.Empty).ToLowerInvariant();
            bool candidateIsVariant = candidateName.Contains("live") ||
                                      candidateName.Contains("remaster");
            bool expectedIsVariant = expectedName.Contains("live") ||
                                     expectedName.Contains("remaster");
            if (candidateIsVariant && !expectedIsVariant)
            {
                score -= 15;
            }

            return score;
        }

        private static int LevenshteinDistance(string first, string second)
        {
            if (first.Length == 0) return second.Length;
            if (second.Length == 0) return first.Length;

            int previousRow, currentRow;
            int[] costs = new int[second.Length + 1];
            for (int column = 0; column <= second.Length; column++)
            {
                costs[column] = column;
            }

            for (int row = 1; row <= first.Length; row++)
            {
                previousRow = costs[0];
                costs[0] = row;

                for (int column = 1; column <= second.Length; column++)
                {
                    currentRow = costs[column];
                    int insertion = costs[column - 1] + 1;
                    int deletion = costs[column] + 1;
                    int substitution = previousRow + (first[row - 1] == second[column - 1] ? 0 : 1);
                    costs[column] = Math.Min(Math.Min(insertion, deletion), substitution);
                    previousRow = currentRow;
                }
            }

            return costs[second.Length];
        }

        private static FullTrack SelectBestTrackMatch(IList<FullTrack> candidates, string expectedTitle, string expectedArtist)
        {
            if (candidates == null || candidates.Count == 0)
            {
                return null;
            }

            FullTrack bestMatch = candidates[0];
            int bestScore = int.MinValue;

            for (int index = 0; index < candidates.Count; index++)
            {
                int score = TrackMatchScore(candidates[index], expectedTitle, expectedArtist);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestMatch = candidates[index];
                }
            }

            return bestMatch;
        }

        private void RefreshPanelUi()
        {
            try
            {
                if (panel == null || panel.IsDisposed || _panelDisposed)
                {
                    return;
                }

                if (panel.InvokeRequired)
                {
                    if (!panel.IsHandleCreated)
                    {
                        return;
                    }

                    panel.BeginInvoke((MethodInvoker)(() =>
                    {
                        if (panel == null || panel.IsDisposed || _panelDisposed)
                        {
                            return;
                        }
                        mbApiInterface.MB_RefreshPanels();
                        panel.Invalidate();
                    }));
                }
                else
                {
                    mbApiInterface.MB_RefreshPanels();
                    panel.Invalidate();
                }
            }
            catch (Exception)
            {
                // Ingore ui refresh failures so the plugin can still run.
            }
        }

        private void PostToUi(Action action)
        {
            try
            {
                if (panel == null || panel.IsDisposed || _panelDisposed)
                {
                    return;
                }

                if (panel.InvokeRequired)
                {
                    if (!panel.IsHandleCreated)
                    {
                        return;
                    }
                    panel.BeginInvoke((Action)(() =>
                    {
                        if (panel == null || panel.IsDisposed || _panelDisposed)
                        {
                            return;
                        }
                        action();
                    }));
                }
                else
                {
                    action();
                }
            }
            catch (Exception ex)
            {
                mbApiInterface.MB_Trace("PostToUi failed: " + ex.GetType().Name + " - " + ex.Message);
            }
        }

        // Latest token we know about (loaded, newly issued, or refreshed). Lets other code get the current
        // access token without re-reading and decrypting the file.
        private static PKCETokenResponse _latestToken;

        private bool SaveToken(PKCETokenResponse token)
        {
            if (token == null) return false;

            _latestToken = token;

            try
            {
                TokenStore.Save(_path, JsonConvert.SerializeObject(token));
                return true;
            }
            catch (Exception e)
            {
                // May run on a background thread (token refresh), so trace instead of showing a dialog.
                mbApiInterface.MB_Trace("SaveToken failed: " + e.GetType().Name + " - " + e.Message);
                return false;
            }
        }

        private PKCETokenResponse LoadToken()
        {
            try
            {
                MigrateLegacyToken();

                var status = TokenStore.TryLoad(_path, out string json, out string error);

                if (status == TokenLoadStatus.Missing)
                {
                    return null;
                }

                if (status == TokenLoadStatus.IoError)
                {
                    // Possibly just locked right now; keep the file and let the caller fall back to sign-in.
                    mbApiInterface.MB_Trace("LoadToken: couldn't read token file: " + error);
                    return null;
                }

                if (status == TokenLoadStatus.Corrupt)
                {
                    mbApiInterface.MB_Trace("LoadToken: token file unreadable, removing it: " + error);
                    TokenStore.Delete(_path);
                    return null;
                }

                PKCETokenResponse token = null;
                try
                {
                    token = JsonConvert.DeserializeObject<PKCETokenResponse>(json);
                }
                catch (JsonException)
                {
                }

                if (token == null || string.IsNullOrWhiteSpace(token.RefreshToken))
                {
                    mbApiInterface.MB_Trace("LoadToken: token file has no usable token, removing it.");
                    TokenStore.Delete(_path);
                    return null;
                }

                _latestToken = token;
                return token;
            }
            catch (Exception e)
            {
                mbApiInterface.MB_Trace("LoadToken failed: " + e.GetType().Name + " - " + e.Message);
                return null;
            }
        }

        // One-time move from the old plain-text token.xml to the encrypted token.dat.
        private void MigrateLegacyToken()
        {
            if (string.IsNullOrEmpty(_legacyTokenPath) || !File.Exists(_legacyTokenPath))
            {
                return;
            }

            try
            {
                if (!File.Exists(_path))
                {
                    string json = File.ReadAllText(_legacyTokenPath);

                    PKCETokenResponse legacy = null;
                    try
                    {
                        legacy = JsonConvert.DeserializeObject<PKCETokenResponse>(json);
                    }
                    catch (JsonException)
                    {
                    }

                    if (legacy != null && !string.IsNullOrWhiteSpace(legacy.RefreshToken))
                    {
                        TokenStore.Save(_path, json);
                    }
                }

                // Only reached if the encrypted copy was written (or wasn't needed), so the plain-text file goes away.
                File.Delete(_legacyTokenPath);
            }
            catch (Exception e)
            {
                // Leave the old file in place and retry next time rather than lose the login.
                mbApiInterface.MB_Trace("MigrateLegacyToken failed: " + e.GetType().Name + " - " + e.Message);
            }
        }

        private void DeleteSavedToken()
        {
            _latestToken = null;

            bool ok = TokenStore.Delete(_path);
            ok &= TokenStore.Delete(_legacyTokenPath);

            if (!ok)
            {
                mbApiInterface.MB_Trace("DeleteSavedToken: couldn't remove one or more token files.");
            }
        }

        private SpotifyClient CreateSpotifyClient(PKCETokenResponse token)
        {
            var authenticator = new PKCEAuthenticator(_clientID, token, "http://127.0.0.1:5000/callback");

            // The authenticator refreshes the access token itself; persist every refreshed token (encrypted).
            authenticator.TokenRefreshed += (sender, refreshed) => SaveToken(refreshed);

            var config = SpotifyClientConfig.CreateDefault()
                .WithAuthenticator(authenticator);
            return new SpotifyClient(config);
        }

        async Task SpotifyWebAuth()
        {
            if (_authInProgress) return;

            if (string.IsNullOrWhiteSpace(_clientID))
            {
                return;
            }

            _authInProgress = true;

            try
            {
                {
                    var token_response = LoadToken();
                    if (token_response != null)
                    {
                        _spotify = CreateSpotifyClient(token_response);

                        // Initialize cache manager
                        _cacheManager = new PlaylistCacheManager(_spotify);

                        // Verify token validity
                        try
                        {
                            await _spotify.Search.Item(new SearchRequest(SearchRequest.Types.Track, "test"));
                            _auth = 1;
                            await TrackSearch();
                            return; // Successfully authenticated from saved token!
                        }
                        catch (APIException apiEx)
                        {
                            int statusCode = apiEx.Response == null ? 0 : (int)apiEx.Response.StatusCode;
                            if (statusCode == 401)
                            {
                                mbApiInterface.MB_Trace("Saved Spotify token was revoked or expired; clearing it.");
                                DeleteSavedToken();
                                _spotify = null;
                                _auth = 0;
                                _trackMissing = 1;
                                _trackSearchError = false;
                                _trackLIBKnown = _albumLIBKnown = _artistLIBKnown = false;
                            }
                            else
                            {
                                _trackMissing = 0;
                                _trackSearchError = true;
                                _auth = 1;
                            }
                            _trackLIB = _albumLIB = _artistLIB = false;
                            _trackLIBKnown = _albumLIBKnown = _artistLIBKnown = false;

                            RefreshPanelUi();

                            if (statusCode != 401)
                            {
                                return;
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Fallback to web auth if any strat up failure happens
            }
            finally
            {
                if (_auth == 1)
                {
                    _authInProgress = false;
                    RefreshPanelUi();
                }
            }

            if (_auth == 1) return;
            //browserutil outh flow
            bool browserOpened = false;
            try
            {

                var (verifier, challenge) = PKCEUtil.GenerateCodes(120);

                var loginRequest = new LoginRequest(
                    new Uri("http://127.0.0.1:5000/callback"), _clientID, LoginRequest.ResponseType.Code)
                {
                    CodeChallengeMethod = "S256",
                    CodeChallenge = challenge,
                    Scope = new[] {
                        Scopes.UserLibraryModify, Scopes.UserFollowModify, Scopes.UserFollowRead, Scopes.UserLibraryRead,
                        Scopes.PlaylistModifyPrivate, Scopes.PlaylistModifyPublic, Scopes.PlaylistReadPrivate
                        }
                };
                var uri = loginRequest.ToUri();

                var server = new EmbedIOAuthServer(new Uri("http://127.0.0.1:5000/callback"), 5000);

                await server.Start(); // to start the server so it can listen to the callback.//

                server.PkceReceived += async (sender, response) =>
                {
                    if (_codeExchanged) return;
                    _codeExchanged = true;

                    await server.Stop();
                    server.Dispose();
                    try
                    {
                        var initialResponse = await new OAuthClient().RequestToken(
                            new PKCETokenRequest(_clientID, response.Code, server.BaseUri, verifier)
                        );

                        _spotify = CreateSpotifyClient(initialResponse);

                        // Initialize cache manager
                        _cacheManager = new PlaylistCacheManager(_spotify);

                        var me = await _spotify.UserProfile.Current();

                        // Save the token encrypted; tell the user if it couldn't be persisted.
                        if (!SaveToken(initialResponse))
                        {
                            PostToUi(() =>
                                MessageBox.Show("Signed in to Spotify, but the login couldn't be saved. " +
                                                "You'll need to sign in again next time MusicBee starts.",
                                                "Spotify Plugin"));
                        }
                        _auth = 1;

                        _searchTerm = mbApiInterface.NowPlaying_GetFileTag(MetaDataType.TrackTitle)
                                    + " "
                                    + mbApiInterface.NowPlaying_GetFileTag(MetaDataType.Artist);

                        PostToUi(() =>
                        {
                            _authInProgress = false;
                            RefreshPanelUi();
                            _ = TrackSearchSafePostAuth();
                        });
                    }
                    catch (Exception ex)
                    {
                        _authInProgress = false;
                        System.Diagnostics.Debug.WriteLine($"OAuth callback failed: {ex.Message}");

                        //making the faiure being displayed and unlockk the paned instead of failing silently
                        PostToUi(() =>
                        {
                            panel.Invalidate();
                            MessageBox.Show("Make sure you have premium access to Spotify:\n" + ex.Message, "Authentication Error");
                        });
                    }
                };

                try
                {
                    BrowserUtil.Open(uri);
                    browserOpened = true;
                }
                catch (Exception)
                {
                    Console.WriteLine("Unable to open URL, manually open: {0}", uri);
                }
            }
            catch (System.Net.WebException)
            {
                _auth = 0;
                _authInProgress = false;
                RefreshPanelUi();
            }
            catch (Exception ex)
            {
                _auth = 0;
                _authInProgress = false;
                Console.WriteLine("Auth error: " + ex.Message);
                RefreshPanelUi();
                return;
            }
            if (!browserOpened)
            {
                //browserOpened never launched, nothing pending - CloseReason the flag
                _authInProgress = false;
                RefreshPanelUi();
            }
        }

        private async Task TrackSearchSafePostAuth()
        {
            try
            {
                await TrackSearch();
            }
            catch (APIException ex)
            {
                System.Diagnostics.Debug.WriteLine($"Search error: {ex.Message}");
                mbApiInterface.MB_Trace("TrackSearch (post-auth) failed: " + ex.GetType().Name + " - " + ex.Message);
            }
            catch (Exception ex)
            {
                mbApiInterface.MB_Trace("TrackSearch (post-auth) failed: " + ex.GetType().Name + " - " + ex.Message);
            }
            finally
            {
                RefreshPanelUi();
            }
        }

        private static bool IsCurrentSearch(long generation)
        {
            return Interlocked.Read(ref _searchGeneration) == generation;
        }

        private async Task LoadArtworkAsync(string imageUrl, long generation)
        {
            if (string.IsNullOrWhiteSpace(imageUrl))
            {
                return;
            }

            // Already cached for this exact URL - nothing to do.
            lock (_artworkLock)
            {
                if (_cachedArtworkUrl == imageUrl && _cachedArtwork != null)
                {
                    return;
                }
            }

            try
            {
                byte[] data = await _artworkHttpClient.GetByteArrayAsync(imageUrl).ConfigureAwait(false);

                if (!IsCurrentSearch(generation))
                {
                    return;
                }

                using (var rawImage = System.Drawing.Image.FromStream(new MemoryStream(data)))
                {
                    var resized = new Bitmap(rawImage, new Size(65, 65));

                    lock (_artworkLock)
                    {
                        _cachedArtwork?.Dispose();
                        _cachedArtwork = resized;
                        _cachedArtworkUrl = imageUrl;
                    }
                }

                if (IsCurrentSearch(generation))
                {
                    RefreshPanelUi();
                }
            }
            catch (Exception ex)
            {
                mbApiInterface.MB_Trace("LoadArtworkAsync failed: " + ex.GetType().Name + " - " + ex.Message);
            }
        }

        public static Bitmap GetCachedArtwork(string forImageUrl)
        {
            lock (_artworkLock)
            {
                return (_cachedArtworkUrl == forImageUrl) ? _cachedArtwork : null;
            }
        }

        public static void ClearArtworkCache()
        {
            lock (_artworkLock)
            {
                _cachedArtwork?.Dispose();
                _cachedArtwork = null;
                _cachedArtworkUrl = null;
            }
        }

        public async Task<FullTrack> TrackSearch()
        {
            long myGeneration = Interlocked.Increment(ref _searchGeneration);
            _trackSearchError = false;

            if (string.IsNullOrWhiteSpace(_searchTerm))
            {
                if (IsCurrentSearch(myGeneration))
                {
                    _trackMissing = 1;
                    _trackSearchError = false;
                    _auth = 1;
                    RefreshPanelUi();
                }
                return null;
            }
            // A proper null check
            if (_spotify == null)
            {
                _trackMissing = 1;
                _trackSearchError = false;
                _trackLIBKnown = _albumLIBKnown = _artistLIBKnown = false;
                RefreshPanelUi();
                return null;
            }

            try
            {
                SearchResponse track;

                if (_searchCache.TryGetValue(_searchTerm, out var cachedTrack))
                {
                    track = cachedTrack;
                }
                else
                {
                    track = await _spotify.Search.Item(
                        new SearchRequest(SearchRequest.Types.Track, _searchTerm)
                    );

                    if (track?.Tracks?.Items != null && track.Tracks.Items.Count > 0)
                    {
                        _searchCache[_searchTerm] = track;

                        if (_searchCache.Count > MaxSearchCacheEntries)
                        {
                            var oldestKey = _searchCache.Keys.FirstOrDefault();
                            if (oldestKey != null)
                            {
                                _searchCache.TryRemove(oldestKey, out _);
                            }
                        }
                    }
                }

                if (!IsCurrentSearch(myGeneration))
                {
                    return null;
                }

                if (track?.Tracks?.Items == null || track.Tracks.Items.Count == 0)
                {
                    _title = _artist = _album = null;
                    _trackID = _albumID = _artistID = _imageURL = null;
                    _trackMissing = 1;
                    _trackSearchError = false;
                    _trackLIB = _albumLIB = _artistLIB = false;
                    _trackLIBKnown = _albumLIBKnown = _artistLIBKnown = false;
                    _auth = 1;
                    RefreshPanelUi();
                    return null;
                }

                string expectedTitle = mbApiInterface.NowPlaying_GetFileTag(MetaDataType.TrackTitle);
                string expectedArtist = mbApiInterface.NowPlaying_GetFileTag(MetaDataType.Artist);
                var item = SelectBestTrackMatch(track.Tracks.Items, expectedTitle, expectedArtist);
                _num = Math.Max(0, track.Tracks.Items.IndexOf(item));

                _title = Truncate(
                    item.Name,
                    largeBold
                );

                _artist = Truncate(
                    string.Join(
                        ", ",
                     from artistItem in item.Artists
                     select artistItem.Name
                    ),
                    smallRegular
                );

                _album = Truncate(
                   item.Album.Name,
                 smallRegular
                );

                _trackID = item.Id;
                _albumID = item.Album.Id;
                _artistID = item.Artists.Count > 0 ? item.Artists[0].Id : null;
                _imageURL = (item.Album.Images != null && item.Album.Images.Count > 0)
                    ? item.Album.Images[0].Url
                    : null;

                _trackMissing = 0;
                _trackSearchError = false;
                _auth = 1;
                _trackLIBKnown = _albumLIBKnown = _artistLIBKnown = false;
                OnPlaylistWidgetTrackChanged();
                RefreshPanelUi();

                _ = LoadArtworkAsync(_imageURL, myGeneration);

                try
                {
                    if (!IsCurrentSearch(myGeneration)) return null;

                    var tracks = new LibraryCheckTracksRequest(new List<string> { "spotify:track:" + _trackID });
                    var albums = new LibraryCheckAlbumsRequest(new List<string> { _albumID });
                    var artist = new FollowCheckCurrentUserRequest(
                        FollowCheckCurrentUserRequest.Type.Artist,
                        new List<string> { _artistID }
                    );

                    async Task<bool?> SafeCheckTracks()
                    {
                        try { return (bool?)(await _spotify.Library.CheckTracks(tracks))[0]; }
                        catch (Exception ex)
                        {
                            mbApiInterface.MB_Trace("TrackSearch (CheckTracks) failed: " + ex.GetType().Name + " - " + ex.Message);
                            return null;
                        }
                    }

                    async Task<bool?> SafeCheckAlbums()
                    {
                        try { return (bool?)(await _spotify.Library.CheckAlbums(albums))[0]; }
                        catch (Exception ex)
                        {
                            mbApiInterface.MB_Trace("TrackSearch (CheckAlbums) failed: " + ex.GetType().Name + " - " + ex.Message);
                            return null;
                        }
                    }

                    async Task<bool?> SafeCheckArtist()
                    {
                        try { return (bool?)(await _spotify.Follow.CheckCurrentUser(artist))[0]; }
                        catch (Exception ex)
                        {
                            mbApiInterface.MB_Trace("TrackSearch (CheckCurrentUser) failed: " + ex.GetType().Name + " - " + ex.Message);
                            return null;
                        }
                    }

                    var trackTask = SafeCheckTracks();
                    var albumTask = SafeCheckAlbums();
                    var artistTask = SafeCheckArtist();

                    await Task.WhenAll(trackTask, albumTask, artistTask);

                    bool? trackSaved = trackTask.Result;
                    bool? albumSaved = albumTask.Result;
                    bool? artistFollowed = artistTask.Result;

                    if (!IsCurrentSearch(myGeneration)) return null;

                    _trackLIBKnown = trackSaved.HasValue;
                    _albumLIBKnown = albumSaved.HasValue;
                    _artistLIBKnown = artistFollowed.HasValue;
                    if (trackSaved.HasValue) _trackLIB = trackSaved.Value;
                    if (albumSaved.HasValue) _albumLIB = albumSaved.Value;
                    if (artistFollowed.HasValue) _artistLIB = artistFollowed.Value;
                    RefreshPanelUi();
                }
                catch (Exception ex)
                {
                    if (IsCurrentSearch(myGeneration))
                    {
                        mbApiInterface.MB_Trace("TrackSearch (library check) failed: " + ex.GetType().Name + " - " + ex.Message);
                        RefreshPanelUi();
                    }
                }

                return null;
            }
            catch (APIException apiEx)
            {
                if (IsCurrentSearch(myGeneration))
                {
                    _trackMissing = 0;
                    _trackSearchError = true;
                    _trackLIB = _albumLIB = _artistLIB = false;
                    _trackLIBKnown = _albumLIBKnown = _artistLIBKnown = false;
                    _auth = 1;

                    var status = apiEx.Response?.StatusCode.ToString() ?? "unknown";
                    var body = apiEx.Response?.Body ?? "(no body)";
                    mbApiInterface.MB_Trace($"TrackSearch (search) failed: APIException {status} - {body}");

                    RefreshPanelUi();
                }
                return null;
            }
            catch (Exception ex)
            {
                if (IsCurrentSearch(myGeneration))
                {
                    _trackMissing = 0;
                    _trackSearchError = true;
                    _trackLIB = _albumLIB = _artistLIB = false;
                    _trackLIBKnown = _albumLIBKnown = _artistLIBKnown = false;
                    _auth = 1;

                    mbApiInterface.MB_Trace("TrackSearch (search) failed: " + ex.GetType().Name + " - " + ex.Message);

                    RefreshPanelUi();
                }
                return null;
            }
        }

        public async Task SaveTrack()
        {
            if (_libraryActionInProgress || _spotify == null) return;
            _libraryActionInProgress = true;
            try
            {
                var track = new LibrarySaveTracksRequest(new List<string> { _trackID });
                await _spotify.Library.SaveTracks(track);
                _trackLIB = true;
                RefreshPanelUi();
            }
            catch (APIUnauthorizedException e)
            {
                Console.WriteLine("Error Status: " + e.Response);
                Console.WriteLine("Error Msg: " + e.Message);
            }
            catch (APIException e)
            {
                Console.WriteLine("Error Status: " + e.Response);
                Console.WriteLine("Error Msg: " + e.Message);
            }
            catch (System.ArgumentOutOfRangeException)
            {
                Console.WriteLine("Song not found!");
            }
            finally
            {
                _libraryActionInProgress = false;
                RefreshPanelUi();
            }
        }

        public async Task SaveAlbum()
        {
            if (_libraryActionInProgress || _spotify == null) return;
            _libraryActionInProgress = true;
            try
            {
                var album = new LibrarySaveAlbumsRequest(new List<string> { _albumID });
                await _spotify.Library.SaveAlbums(album);
                _albumLIB = true;
                RefreshPanelUi();
            }
            catch (APIUnauthorizedException e)
            {
                Console.WriteLine("Error Status: " + e.Response);
                Console.WriteLine("Error Msg: " + e.Message);
            }
            catch (APIException e)
            {
                Console.WriteLine("Error Status: " + e.Response);
                Console.WriteLine("Error Msg: " + e.Message);
            }
            catch (System.ArgumentOutOfRangeException)
            {
                Console.WriteLine("Song not found!");
            }
            finally
            {
                _libraryActionInProgress = false;
                RefreshPanelUi();
            }
        }

        public async Task FollowArtist()
        {
            if (_libraryActionInProgress || _spotify == null) return;
            _libraryActionInProgress = true;
            try
            {
                var artist = new FollowRequest(FollowRequest.Type.Artist, new List<string> { _artistID });
                await _spotify.Follow.Follow(artist);
                _artistLIB = true;
                RefreshPanelUi();
            }
            catch (APIUnauthorizedException e)
            {
                Console.WriteLine("Error Status: " + e.Response);
                Console.WriteLine("Error Msg: " + e.Message);
            }
            catch (APIException e)
            {
                Console.WriteLine("Error Status: " + e.Response);
                Console.WriteLine("Error Msg: " + e.Message);
            }
            catch (System.ArgumentOutOfRangeException)
            {
                Console.WriteLine("Song not found!");
            }
            finally
            {
                _libraryActionInProgress = false;
                RefreshPanelUi();
            }
        }

        public async Task RemoveTrack()
        {
            if (_libraryActionInProgress || _spotify == null) return;
            _libraryActionInProgress = true;
            try
            {
                var track = new LibraryRemoveTracksRequest(new List<string> { _trackID });
                await _spotify.Library.RemoveTracks(track);
                _trackLIB = false;
                RefreshPanelUi();
            }
            catch (APIUnauthorizedException e)
            {
                Console.WriteLine("Error Status: " + e.Response);
                Console.WriteLine("Error Msg: " + e.Message);
            }
            catch (APIException e)
            {
                Console.WriteLine("Error Status: " + e.Response);
                Console.WriteLine("Error Msg: " + e.Message);
            }
            catch (System.ArgumentOutOfRangeException)
            {
                Console.WriteLine("Song not found!");
            }
            finally
            {
                _libraryActionInProgress = false;
                RefreshPanelUi();
            }
        }

        public async Task RemoveAlbum()
        {
            if (_libraryActionInProgress || _spotify == null) return;
            _libraryActionInProgress = true;
            try
            {
                var album = new LibraryRemoveAlbumsRequest(new List<string> { _albumID });
                await _spotify.Library.RemoveAlbums(album);
                _albumLIB = false;
                RefreshPanelUi();
            }
            catch (APIUnauthorizedException e)
            {
                Console.WriteLine("Error Status: " + e.Response);
                Console.WriteLine("Error Msg: " + e.Message);
            }
            catch (APIException e)
            {
                Console.WriteLine("Error Status: " + e.Response);
                Console.WriteLine("Error Msg: " + e.Message);
            }
            catch (System.ArgumentOutOfRangeException)
            {
                Console.WriteLine("Song not found!");
            }
            finally
            {
                _libraryActionInProgress = false;
                RefreshPanelUi();
            }
        }

        public async Task UnfollowArtist()
        {
            if (_libraryActionInProgress || _spotify == null) return;
            _libraryActionInProgress = true;
            try
            {
                var artist = new UnfollowRequest(UnfollowRequest.Type.Artist, new List<string> { _artistID });
                await _spotify.Follow.Unfollow(artist);
                _artistLIB = false;
                RefreshPanelUi();
            }
            catch (APIUnauthorizedException e)
            {
                Console.WriteLine("Error Status: " + e.Response);
                Console.WriteLine("Error Msg: " + e.Message);
            }
            catch (APIException e)
            {
                Console.WriteLine("Error Status: " + e.Response);
                Console.WriteLine("Error Msg: " + e.Message);
            }
            catch (System.ArgumentOutOfRangeException)
            {
                Console.WriteLine("Song not found!");
            }
            finally
            {
                _libraryActionInProgress = false;
                RefreshPanelUi();
            }
        }

        public Boolean CheckTrack(string id)
        {
            MessageBox.Show("CHECK TRACK: " + id);

            var tracks = new LibraryCheckTracksRequest(
                new List<String> { "spotify:track:" + id }
                );

            try
            {
                var result = _spotify.Library.CheckTracks(tracks).Result;

                MessageBox.Show(
                    "CHECK TRACK RESULT\n\n" +
                    "Count: " + result.Count + "\n" +
                    "Saved: " + result[0]
                );

                _trackLIB = result[0];
                return result[0];
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "CHECK TRACK ERROR\n\n" +
                    ex.GetType().FullName + "\n\n" +
                    ex.Message
                );

                throw;
            }
        }

        public Boolean CheckAlbum(string id)
        {
            var albums = new LibraryCheckAlbumsRequest(new List<String> { id });

            List<bool> albumsSaved = _spotify.Library.CheckAlbums(albums).Result;
            if (albumsSaved.ElementAt(0))
            {
                _albumLIB = true;
                return true;
            }
            else
            {
                _albumLIB = false;
                return false;
            }
        }

        public Boolean CheckArtist(string id)
        {
            var artist = new FollowCheckCurrentUserRequest(FollowCheckCurrentUserRequest.Type.Artist, new List<string> { id });

            List<bool> artistFollowed = _spotify.Follow.CheckCurrentUser(artist).Result;
            if (artistFollowed.ElementAt(0))
            {
                _artistLIB = true;
                return true;
            }
            else
            {
                _artistLIB = false;
                return false;
            }
        }
    }
}