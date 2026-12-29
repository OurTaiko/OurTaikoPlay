using System.Collections.Generic;
using System.Threading.Tasks;
using OurTaiko.Multi;
using OurTaiko.Online;
using UnityEngine;

namespace OurTaiko
{
    /// <remarks>
    /// "How was this chart?": the player's vote on the chart just played, asked once when they
    /// leave the result of a play alone (single play, ゴーストバトル, マルチ演奏, a remote partner). It is the website's
    /// up or down vote, so it is asked only where it can be given and has not been: a server's
    /// chart, the player signed in there, a play of their own (not auto play), and no vote of
    /// theirs on it yet. Two players at one screen are not asked. After an upvote a player who has
    /// playlists of their own on that server is asked whether to add the chart to one.
    /// </remarks>
    public sealed partial class ResultScene
    {
        OnlineChart ratingChart;
        int ratingSeat;
        Task<int?> myVote;
        Task<IReadOnlyList<OwnPlaylist>> ownPlaylists;
        bool ratingAsked;

        /// <summary>The player's vote on the chart has been asked of the server and answered.</summary>
        public bool RatingKnown => myVote == null || myVote.IsCompleted;
        /// <summary>The player's playlists have been asked of the server too and answered.</summary>
        public bool PlaylistsKnown => ownPlaylists == null || ownPlaylists.IsCompleted;

        /// <summary>
        /// Asks the server whether the player has voted on the chart, when the vote can be given.
        /// The reveal gives the answer time to come.
        /// </summary>
        /// <param name="song">The play this entry committed.</param>
        void PrepareRating(SongDefinition song, PlayResult result2P)
        {
            if (song == null || (result2P != null && !switcher.PlaysGhost)) return;
            var own = switcher.PlaysGhost && switcher.Request.Ghost.PlayerLane == 1 ? switcher.ResultOf(1) : Result;
            var online = OnlineManager.Instance;
            var chart = online != null ? online.ChartOf(song) : null;
            if (own == null || !own.IsRecordable || chart == null) return;
            ratingChart = chart;
            ratingSeat = switcher.Lead.Index();
            myVote = online.Client.MyVoteAsync(chart, ratingSeat);
            ownPlaylists = OwnPlaylistsAsync(online.Client);
        }

        /// <summary>The player's playlists, asked for once it is known that the vote will be; null when it will not.</summary>
        async Task<IReadOnlyList<OwnPlaylist>> OwnPlaylistsAsync(OnlineClient client)
            => await myVote == 0 ? await client.OwnPlaylistsAsync(ratingChart, ratingSeat) : null;

        /// <summary>
        /// Opens the prompt, once, when the server has answered that the player has not voted.
        /// Leaving waits for the answer when there is a vote to ask for. A player who leaves before
        /// the server has said whether they voted is not asked.
        /// </summary>
        /// <returns>True when the prompt opened; the result is left once it is answered.</returns>
        bool AskRating()
        {
            if (ratingAsked || myVote == null || !myVote.IsCompletedSuccessfully || myVote.Result != 0) return false;
            ratingAsked = true;
            if (Rating == null)
            {
                Rating = new ChartRatingPrompt(RatingLayer, Rate);
                sfx.PrepareAudioEffects(MultiArt.Load().ka);
            }
            Rating.Open(Result.Title);
            return true;
        }

        /// <summary>
        /// The player's own drum: ka moves between the answers, don gives the focused one; Back is
        /// "not now". The playlists are a list: the menu keys work it as well (PlateUi.ReadKeys).
        /// </summary>
        void HandleRatingInput()
        {
            if (Playlists != null && Playlists.IsOpen)
            {
                PlateUi.ReadKeys(Playlists.Close, Playlists.Press, Move, Move);
                return;
                void Move(int delta) { Playlists.Move(delta); sfx.PlayAudioOneShot(MultiArt.Load().ka); }
            }
            if (InputManager.GetKeyDown(InputKey.Back)) { Rating.Choose(ChartRatingPrompt.Skip); return; }
            foreach (var press in InputManager.Players[switcher.Lead.Index()].PressesThisFrame)
            {
                if (press.Key.IsKa()) { Rating.Move(press.Key.IsRight() ? 1 : -1); sfx.PlayAudioOneShot(MultiArt.Load().ka); }
                else Rating.Press();
                break;
            }
        }

        /// <summary>
        /// An answer: the vote goes up in the background (it outlives this scene) and the result is
        /// left, after an upvote once the playlists have been offered.
        /// </summary>
        void Rate(string answer)
        {
            int value = answer == ChartRatingPrompt.Good ? 1 : answer == ChartRatingPrompt.Bad ? -1 : 0;
            if (value != 0) _ = OnlineManager.Instance.Client.VoteAsync(ratingChart, value, ratingSeat);
            sfx.PlayAudioOneShot(don);
            if (value != 1 || !AskPlaylist()) GoOnFromRating();
        }

        void GoOnFromRating()
        {
            if (!GoOnRemote()) Leave();
        }

        /// <summary>
        /// Opens the playlists, when the server has answered with any by now. As with the vote, a
        /// player who is quicker than the server is not asked.
        /// </summary>
        /// <returns>True when they opened; the result is left once the player goes on from them.</returns>
        bool AskPlaylist()
        {
            if (ownPlaylists == null || !ownPlaylists.IsCompletedSuccessfully || !(ownPlaylists.Result is { Count: > 0 } playlists)) return false;
            Playlists = new ChartPlaylistPrompt(RatingLayer, AddToPlaylist, () => { sfx.PlayAudioOneShot(don); GoOnFromRating(); });
            Playlists.Open(Result.Title, playlists);
            return true;
        }

        Task<bool> AddToPlaylist(OwnPlaylist playlist)
        {
            sfx.PlayAudioOneShot(don);
            return OnlineManager.Instance.AddToPlaylistAsync(ratingChart, playlist.Id, ratingSeat);
        }
    }
}
