using System;
using System.Linq;
using System.Reflection;
using GHPC.Weapons;
using HarmonyLib;
using MelonLoader;
using UnityEngine;

namespace T34_54
{
    internal static class ReloadSetup
    {
        const float ReloadSeconds = 9.7f;
        static readonly FieldInfo Duration = AccessTools.Field(typeof(AmmoFeed.ReloadStage), "Duration");
        static readonly FieldInfo Total = AccessTools.Field(typeof(AmmoFeed), "_totalReloadTime");
        static readonly MethodInfo Clone = AccessTools.Method(typeof(object), "MemberwiseClone");

        internal static bool Apply(AmmoFeed feed)
        {
            var stages = feed?.ClipReloadStages;
            if (Duration == null || Total == null || Clone == null || stages == null || stages.Length == 0
                || stages.Any(stage => stage == null || stage.WaitForCarousel))
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: cannot safely set the main-gun reload time; retaining the base reload.");
                return false;
            }

            float original = stages.Sum(stage => (float)Duration.GetValue(stage));
            if (float.IsNaN(original) || float.IsInfinity(original) || original <= 0f)
            {
                MelonLogger.Error($"{T34_54Mod.FriendlyName}: invalid base reload duration {original}; retaining the base reload.");
                return false;
            }

            var ownStages = stages.Select(stage =>
            {
                var copy = (AmmoFeed.ReloadStage)Clone.Invoke(stage, null);
                float seconds = (float)Duration.GetValue(stage) * ReloadSeconds / original;
                Duration.SetValue(copy, seconds);
                copy.LiveDuration = seconds;
                return copy;
            }).ToArray();
            feed.ClipReloadStages = ownStages;
            Total.SetValue(feed, 0f);
            MelonLogger.Msg($"{T34_54Mod.FriendlyName}: main-gun reload set to {ReloadSeconds:F1} seconds before crew penalties (current {feed.TotalReloadTime:F1} seconds).");
            ReloadAudio.Install(feed);
            return true;
        }
    }

    internal sealed class ReloadAudio : MonoBehaviour
    {
        const float QuietPoint = 1.65f;
        const float TimingTolerance = 0.05f;
        static readonly FieldInfo FeedTime = AccessTools.Field(typeof(AmmoFeed), "_clipFeedTime");
        static readonly MethodInfo CanContinue = AccessTools.PropertyGetter(typeof(AmmoFeed), "CanContinueReloading");

        AmmoFeed _feed;
        AudioSource _source;
        Func<bool> _canContinue;
        bool _active;
        bool _paused;

        internal static void Install(AmmoFeed feed)
        {
            var stages = feed.ClipReloadStages;
            var source = stages.Length == 1 ? stages[0].StageAudio : null;
            var clip = source != null ? source.clip : null;
            if (FeedTime == null || CanContinue == null || source == null || clip == null
                || clip.name != "LAxemann_reload_6s" || clip.length < 5.9f || clip.length > 6.1f
                || source.loop || !Mathf.Approximately(source.pitch, 1f)
                || (stages[0].StageClips != null && stages[0].StageClips.Length != 0))
            {
                MelonLogger.Warning($"{T34_54Mod.FriendlyName}: unsupported reload audio or game API; keeping the original reload sound.");
                return;
            }

            var component = feed.gameObject.AddComponent<ReloadAudio>();
            component._feed = feed;
            component._source = source;
            component._canContinue = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), feed, CanContinue);
            feed.ReloadStageStarted += component.OnStageStarted;
            MelonLogger.Msg($"{T34_54Mod.FriendlyName}: reload sound timing enabled for {clip.name}.");
        }

        void OnStageStarted(int stage)
        {
            if (stage != 0) return;
            _active = true;
            _paused = false;
        }

        void LateUpdate()
        {
            if (!_active) return;
            if (_feed == null || _source == null || !_feed.Reloading)
            {
                StopSound();
                return;
            }

            float scale = Time.timeScale;
            bool stalled = !_feed.isActiveAndEnabled || !_canContinue() || scale <= 0f;
            if (!stalled)
            {
                _source.pitch = Mathf.Clamp(scale, 0.01f, 3f);
                float remaining = Mathf.Max(0f, _feed.TotalReloadTime - (float)FeedTime.GetValue(_feed));
                float position = _source.time;
                float gameSecondsPerClipSecond = scale / _source.pitch;
                float tail = (_source.clip.length - position) * gameSecondsPerClipSecond;
                if (position >= QuietPoint && remaining + 0.25f < tail)
                {
                    position = Mathf.Clamp(_source.clip.length - remaining / gameSecondsPerClipSecond, position, _source.clip.length - 0.01f);
                    _source.time = position;
                    tail = (_source.clip.length - position) * gameSecondsPerClipSecond;
                }
                stalled = position >= QuietPoint && remaining > tail + TimingTolerance;
            }

            if (stalled && !_paused)
            {
                _source.Pause();
                _paused = true;
            }
            else if (!stalled && _paused)
            {
                _source.UnPause();
                _paused = false;
            }
        }

        void OnDestroy()
        {
            if (_feed != null) _feed.ReloadStageStarted -= OnStageStarted;
            StopSound();
        }

        void StopSound()
        {
            if (_source != null)
            {
                _source.Stop();
                _source.pitch = 1f;
            }
            _active = false;
            _paused = false;
        }
    }
}
