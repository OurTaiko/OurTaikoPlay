using System;
using System.Threading;
using System.Threading.Tasks;
using OurTaiko.Online;
using UnityEngine;

namespace OurTaiko.World
{
    /// <summary>
    /// The nameplate over a person's head, turned to the eye that looks at the hall (WorldPerson.Eye): the one
    /// their account wears on the site, which anybody may read. Until it has come, and when it cannot be had,
    /// a plain one with the nickname. It moves only near the eye, and is not there from far away.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PersonPlate : MonoBehaviour
    {
        const float Breadth = 0.86f, OverHead = 0.17f;
        /// <summary>Metres from the eye within which its pictures move, and within which it is seen; a little more to go back.</summary>
        const float Moves = 5, Seen = 14, Slack = 0.5f;

        WorldPerson person;
        NameplateView view;
        CancellationTokenSource gone;

        public string UserId { get; private set; } = "";

        /// <summary>A plate over `person`, showing the nickname at once and the account's plate as it comes.</summary>
        public static PersonPlate Create(WorldPerson person, string userId, string nickname)
        {
            var made = new GameObject("Plate", typeof(RectTransform), typeof(Canvas)) { layer = person.gameObject.layer };
            made.transform.SetParent(person.transform, false);
            made.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            var rect = (RectTransform)made.transform;
            rect.sizeDelta = new Vector2(NameplateLayout.Width, NameplateLayout.Height);
            rect.localScale = Vector3.one * (Breadth / NameplateLayout.Width);
            var plate = made.AddComponent<PersonPlate>();
            plate.person = person;
            plate.view = Instantiate(Resources.Load<NameplateView>(NameplateView.Resource), made.transform, false);
            foreach (var each in plate.view.GetComponentsInChildren<Transform>(true)) each.gameObject.layer = made.layer;
            plate.view.Place(0, 0);
            plate.Show(userId, nickname);
            return plate;
        }

        /// <summary>Whose plate it is.</summary>
        public void Show(string userId, string nickname)
        {
            gone?.Cancel();
            gone = new CancellationTokenSource();
            UserId = userId ?? "";
            view.Pin(Named(nickname), 0);
            if (UserId.Length > 0) _ = FetchAsync(UserId, nickname, gone.Token);
        }

        /// <summary>Nobody here is 1P or 2P, so the plate says neither.</summary>
        static PlayerInfo Named(string nickname) => new PlayerInfo { name = nickname ?? "", plateBadge = "off" };

        async Task FetchAsync(string userId, string nickname, CancellationToken cancel)
        {
            try
            {
                var worn = await OnlineManager.EnsureInstance().NameplateOfAsync(userId, cancel);
                if (cancel.IsCancellationRequested) return;
                var player = Named(nickname);
                worn.WearOn(player);
                view.Pin(player, 0);
            }
            catch (Exception) when (cancel.IsCancellationRequested) { }
            catch (Exception error) { Log.Warn("World", "The nameplate of " + userId + " cannot be shown: " + error.Message); }
        }

        void OnDestroy() => gone?.Cancel();

        void LateUpdate() => Follow();

        /// <summary>Puts it over the head and towards the eye. Every frame's own work, and PersonPreview's.</summary>
        public void Follow()
        {
            transform.localPosition = new Vector3(0, (person.Model?.Body.Height ?? 1.7f) + OverHead, 0);
            var eye = WorldPerson.Eye;
            if (eye == null) return;
            transform.rotation = eye.rotation;
            float away = Vector3.Distance(eye.position, transform.position);
            bool seen = away < Seen + (view.gameObject.activeSelf ? Slack : 0);
            if (view.gameObject.activeSelf != seen) view.gameObject.SetActive(seen);
            bool moves = away < Moves + (view.enabled ? Slack : 0);
            if (view.enabled != moves) view.enabled = moves;
        }
    }
}
