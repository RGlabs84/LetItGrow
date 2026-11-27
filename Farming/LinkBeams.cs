using System.Collections.Generic;
using UnityEngine;

namespace LetItGrow.Farming
{
    // The Scarecrow <-> Silo link drawn with VANILLA'S OWN workbench-extension beam - the line that
    // runs from a chopping block or tanning rack to its workbench while you place or hover it - so a
    // farm link reads the way every Valheim player already reads "these two belong together".
    //
    // HOW VANILLA DRAWS IT (StationExtension.StartConnectionEffect): instantiate m_connectionPrefab at
    // the extension's connection point, LookRotation toward the station, localScale.z = distance - the
    // prefab is a unit-length beam along +Z. This class does exactly that, keyed per pair, and lets
    // each beam lapse after a short timeout unless something asks for it again (vanilla's own
    // Invoke("StopConnectionEffect", timeout)), so a caller simply re-asks every frame it wants one -
    // while a panel is open, or while the player is hovering a piece.
    //
    // THE PREFAB IS BORROWED, NOT SHIPPED: the first StationExtension in ZNetScene whose
    // m_connectionPrefab is set (vanilla has several; which one is irrelevant, they share the effect).
    // If a future build has none, there is simply no beam and one log line - the links still work.
    // Client-side and purely visual: nothing here touches a ZDO.
    public class LinkBeams : MonoBehaviour
    {
        private const float DefaultTimeout = 0.3f;

        private static LinkBeams _instance;
        private static GameObject _prefab;
        private static bool _searched;

        private class Beam
        {
            public GameObject Go;
            public float Until;
        }

        private readonly Dictionary<long, Beam> _beams = new Dictionary<long, Beam>();
        private readonly List<long> _expired = new List<long>();

        /// <summary>Show (or keep showing) a beam between two pieces for a moment.</summary>
        public static void Pulse(Component from, Component to, float timeout = DefaultTimeout)
        {
            if (from == null || to == null || !FindPrefab()) return;
            if (_instance == null)
            {
                GameObject holder = new GameObject("LetItGrow_LinkBeams");
                DontDestroyOnLoad(holder);
                _instance = holder.AddComponent<LinkBeams>();
            }
            _instance.Show(from, to, timeout);
        }

        private void Show(Component from, Component to, float timeout)
        {
            long key = ((long)from.GetInstanceID() << 32) ^ (uint)to.GetInstanceID();
            Vector3 a = ConnectionPoint(from);
            Vector3 b = ConnectionPoint(to);
            Vector3 v = b - a;
            if (v.sqrMagnitude < 0.01f) return;

            if (!_beams.TryGetValue(key, out Beam beam) || beam.Go == null)
            {
                beam = new Beam { Go = Instantiate(_prefab, a, Quaternion.identity) };
                _beams[key] = beam;
            }
            beam.Go.transform.position = a;
            beam.Go.transform.rotation = Quaternion.LookRotation(v.normalized);
            beam.Go.transform.localScale = new Vector3(1f, 1f, v.magnitude);
            beam.Until = Time.time + timeout;
        }

        private void Update()
        {
            _expired.Clear();
            foreach (KeyValuePair<long, Beam> pair in _beams)
            {
                if (pair.Value.Go == null || Time.time > pair.Value.Until) _expired.Add(pair.Key);
            }
            foreach (long key in _expired)
            {
                if (_beams[key].Go != null) Destroy(_beams[key].Go);
                _beams.Remove(key);
            }
        }

        // Chest height on both pieces rather than their feet: the beam runs between the objects you
        // look at, not along the ground where crops and terrain would swallow it.
        private static Vector3 ConnectionPoint(Component piece) => piece.transform.position + Vector3.up * 1.2f;

        private static bool FindPrefab()
        {
            if (_prefab != null) return true;
            if (_searched || ZNetScene.instance == null) return false;
            _searched = true;

            foreach (GameObject candidate in ZNetScene.instance.m_prefabs)
            {
                StationExtension extension = candidate != null ? candidate.GetComponent<StationExtension>() : null;
                if (extension != null && extension.m_connectionPrefab != null)
                {
                    _prefab = extension.m_connectionPrefab;
                    Plugin.Log.LogInfo($"LetItGrow: Scarecrow/Silo link beams borrow '{_prefab.name}' from '{candidate.name}'.");
                    return true;
                }
            }
            Plugin.Log.LogWarning("LetItGrow: no workbench-extension connection effect found in this build - Scarecrow/Silo links work, but are not drawn.");
            return false;
        }
    }
}
