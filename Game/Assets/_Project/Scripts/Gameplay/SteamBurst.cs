using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Dense steam that blinds the player. While the view is fully occluded <see cref="Peak"/> fires, which is where
    /// the corridor swap happens. <see cref="Occlusion"/> reports how white-out the camera currently is.
    /// </summary>
    public class SteamBurst : MonoBehaviour
    {
        private static readonly List<SteamBurst> Active = new List<SteamBurst>();

        [SerializeField] private ParticleSystem[] puffs;
        [SerializeField] private float duration = 4.2f;
        [SerializeField] private float radius = 7f;
        [SerializeField, Range(0.2f, 0.8f)] private float peakAt = 0.42f;

        private float _t = -1f; private bool _peaked; private AudioSource _hiss;
        private Vector3 _viewAtRepair;
        public event Action Peak;
        public bool IsPlaying => _t >= 0f;

        private float Envelope(float p) => Mathf.SmoothStep(0f, 1f, p / 0.18f) * (1f - Mathf.SmoothStep(0f, 1f, (p - 0.72f) / 0.28f));

        public static float Occlusion(Vector3 camPos)
        {
            float o = 0f;
            foreach (var s in Active)
            {
                if (s == null || s._t < 0f) continue;
                o = Mathf.Max(o, s.OpacityAt(camPos));
            }
            return o;
        }

        private float OpacityAt(Vector3 view)
        {
            float ventDistance = Vector3.Distance(view, transform.position);
            float repairDistance = Vector3.Distance(view, _viewAtRepair) * 0.5f;
            float proximity = Mathf.Clamp01(1f - Mathf.Min(ventDistance, repairDistance) / radius);
            return Mathf.Clamp01(proximity * Envelope(_t / duration) * 1.25f);
        }

        internal bool IsOpaqueAt(Vector3 view) => IsPlaying && OpacityAt(view) >= 1f;

        public void Play(Vector3 viewAtRepair)
        {
            if (_t >= 0f) return;
            _t = 0f; _peaked = false;
            _viewAtRepair = viewAtRepair;
            foreach (var p in puffs) if (p != null) p.Play();
            _hiss = ProceduralAudio.PlayAt(ProceduralAudio.Hiss(), transform.position, 1f, 25f, 0.8f);
            NoiseEvents.Emit(transform.position, 18f);
            if (!Active.Contains(this)) Active.Add(this);
        }

        private void Update()
        {
            if (_t < 0f) return;
            _t += Time.deltaTime;
            if (!_peaked && _t / duration >= peakAt) { _peaked = true; Peak?.Invoke(); }
            if (_t >= duration)
            {
                _t = -1f; Active.Remove(this);
                foreach (var p in puffs) if (p != null) p.Stop();
            }
        }

        private void OnDisable() { Active.Remove(this); }
    }
}
