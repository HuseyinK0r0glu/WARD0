using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Small, calm head movement for a miner standing in the cell. Runs in LateUpdate and adds a limited yaw / pitch on
    /// top of whatever pose the Animator produced, shared between the neck (30%) and the head (70%). The miner looks at
    /// the player through the glass, but every few seconds drifts a little to the side or down and comes back, so it
    /// never tracks like a turret. Frozen while the pause menu is up. <see cref="LockOnTarget"/> drops the drift and
    /// snaps the gaze onto the player (ambush); <see cref="Release"/> fades the offset out (leaving, burning).
    /// Added at runtime by <see cref="MinerSubject"/>, so prefabs need no wiring.
    /// </summary>
    public class MinerSubtleLook : MonoBehaviour
    {
        private const float MaxYaw = 24f, MaxPitch = 10f;                 // hard limits of the added rotation (degrees); roll is never added
        private const float DriftYawMin = 5f, DriftYawMax = 12f, DriftDown = 6f, DriftUp = 4f;
        private const float GazeMin = 3.5f, GazeMax = 8f, AwayMin = 1.1f, AwayMax = 2.4f;   // seconds on the player / looking away
        private const float CalmSeconds = 0.6f, LockSeconds = 0.09f;      // smoothing time of the turn
        private const float MaxTurnSpeed = 70f, FadeSeconds = 0.35f;
        private const float NeckShare = 0.3f, HeadShare = 0.7f;
        private const float TargetRetrySeconds = 0.5f;

        private Transform _neck, _head, _target;
        private float _facingYawOffset, _targetRetry;
        private System.Random _rng;
        private float _yaw, _pitch, _yawVel, _pitchVel, _weight, _driftYaw, _driftPitch, _phaseT;
        private bool _active = true, _locked, _away;
        // pose the Animator left on each bone and the pose written over it, to tell a fresh pose from our own leftover
        private Quaternion _neckBase, _neckWritten, _headBase, _headWritten; private bool _wrote;

        /// <summary>Adds the component to <paramref name="host"/> and binds it to the rig's neck and head. Returns null when the rig has no head bone.</summary>
        public static MinerSubtleLook Attach(GameObject host, Animator animator, float facingYawOffset, int seed)
        {
            if (host == null || animator == null) return null;
            Transform head = null, neck = null;
            if (animator.isHuman) { head = animator.GetBoneTransform(HumanBodyBones.Head); neck = animator.GetBoneTransform(HumanBodyBones.Neck); }
            if (head == null) FindByName(animator.transform, ref head, ref neck);   // generic rig
            if (head == null) return null;
            var look = host.AddComponent<MinerSubtleLook>();
            look._head = head; look._neck = neck; look._facingYawOffset = facingYawOffset;
            look._rng = new System.Random(seed * 7919 + 17);
            look._phaseT = Mathf.Lerp(1.5f, GazeMax, (float)look._rng.NextDouble());
            return look;
        }

        /// <summary>Generic rigs: the bones whose name (after any "prefix:") is exactly head / neck.</summary>
        private static void FindByName(Transform t, ref Transform head, ref Transform neck)
        {
            string n = t.name; int colon = n.LastIndexOf(':'); if (colon >= 0) n = n.Substring(colon + 1);
            if (head == null && string.Equals(n, "head", System.StringComparison.OrdinalIgnoreCase)) head = t;
            else if (neck == null && string.Equals(n, "neck", System.StringComparison.OrdinalIgnoreCase)) neck = t;
            for (int i = 0; i < t.childCount; i++) FindByName(t.GetChild(i), ref head, ref neck);
        }

        /// <summary>Ambush: no more glances, the head goes straight to the player and stays there.</summary>
        public void LockOnTarget() { _locked = true; _away = false; _driftYaw = _driftPitch = 0f; _active = true; }

        /// <summary>Fade the added rotation out and leave the pose to the Animator.</summary>
        public void Release() { _active = false; }

        private void LateUpdate()
        {
            if (PauseMenuOverlay.IsPaused || _head == null) return;
            float dt = Time.deltaTime; if (dt <= 0f) return;

            // the Animator did not write this frame (our rotation is still on the bone): start again from its pose, not from ours
            if (_wrote)
            {
                if (_neck != null && _neck.localRotation == _neckWritten) _neck.localRotation = _neckBase;
                if (_head.localRotation == _headWritten) _head.localRotation = _headBase;
            }
            if (_neck != null) _neckBase = _neck.localRotation;
            _headBase = _head.localRotation;

            _weight = Mathf.MoveTowards(_weight, _active ? 1f : 0f, dt / FadeSeconds);
            if (_target == null)
            {
                _targetRetry -= dt;
                if (_targetRetry <= 0f) { _targetRetry = TargetRetrySeconds; var cam = Camera.main; if (cam != null) _target = cam.transform; }
            }
            if (!_locked) TickDrift(dt);

            // where the body faces (the root may carry a model yaw offset), and the target in that frame
            var facing = transform.rotation * Quaternion.Euler(0f, -_facingYawOffset, 0f);
            float wantYaw = 0f, wantPitch = 0f;
            if (_target != null && _active)
            {
                var local = Quaternion.Inverse(facing) * (_target.position - _head.position);
                float flat = Mathf.Sqrt(local.x * local.x + local.z * local.z);
                if (flat > 0.05f) { wantYaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg; wantPitch = Mathf.Atan2(local.y, flat) * Mathf.Rad2Deg; }
            }
            wantYaw = Mathf.Clamp(wantYaw + _driftYaw, -MaxYaw, MaxYaw);
            wantPitch = Mathf.Clamp(wantPitch + _driftPitch, -MaxPitch, MaxPitch);
            float smooth = _locked ? LockSeconds : CalmSeconds, speed = _locked ? 600f : MaxTurnSpeed;
            _yaw = Mathf.SmoothDamp(_yaw, wantYaw, ref _yawVel, smooth, speed, dt);
            _pitch = Mathf.SmoothDamp(_pitch, wantPitch, ref _pitchVel, smooth, speed, dt);

            float yaw = _yaw * _weight, pitch = _pitch * _weight;
            if (Mathf.Abs(yaw) < 0.01f && Mathf.Abs(pitch) < 0.01f) { _wrote = false; return; }
            Vector3 up = Vector3.up, right = facing * Vector3.right;
            // the head is a child of the neck, so the two shares add up to the full angle at the head
            if (_neck != null)
            {
                _neck.rotation = Turn(yaw * NeckShare, pitch * NeckShare, up, right) * _neck.rotation;
                _head.rotation = Turn(yaw * HeadShare, pitch * HeadShare, up, right) * _head.rotation;
                _neckWritten = _neck.localRotation;
            }
            else _head.rotation = Turn(yaw, pitch, up, right) * _head.rotation;
            _headWritten = _head.localRotation; _wrote = true;
        }

        /// <summary>World-space yaw about up, then pitch about the body's right axis (positive pitch looks up). No roll.</summary>
        private static Quaternion Turn(float yaw, float pitch, Vector3 up, Vector3 right)
        {
            return Quaternion.AngleAxis(yaw, up) * Quaternion.AngleAxis(-pitch, right);
        }

        /// <summary>Mostly on the player; now and then a short glance a little to one side and usually slightly down.</summary>
        private void TickDrift(float dt)
        {
            _phaseT -= dt; if (_phaseT > 0f) return;
            _away = !_away;
            if (_away)
            {
                float side = _rng.NextDouble() < 0.5 ? -1f : 1f;
                _driftYaw = side * Mathf.Lerp(DriftYawMin, DriftYawMax, (float)_rng.NextDouble());
                _driftPitch = Mathf.Lerp(-DriftDown, DriftUp, (float)_rng.NextDouble());
                _phaseT = Mathf.Lerp(AwayMin, AwayMax, (float)_rng.NextDouble());
            }
            else
            {
                _driftYaw = _driftPitch = 0f;
                _phaseT = Mathf.Lerp(GazeMin, GazeMax, (float)_rng.NextDouble());
            }
        }
    }
}
