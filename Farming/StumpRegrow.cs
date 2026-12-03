using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace LetItGrow.Farming
{
    // STUMP REGROWTH (0.5.0). A felled tree's stump grows back into the same tree after
    // 'Stump Regrow Seconds' (default 360) of REAL time, and a stump someone clears never comes back.
    //
    // How a tree falls (1.0.32, TreeBase.cs): RPC_Damage runs on the tree's ZDO owner - usually the
    // client of whoever is near - and at 0 health calls SpawnLog, which instantiates the log and then
    // m_stubPrefab at the tree's own position, rotation and scale. So:
    //
    //  1. RECORD on the felling machine. A SpawnLog postfix sends the server (routed RPC) the stump's
    //     prefab, position, rotation, scale and the felled tree's prefab - so the EXACT tree comes back,
    //     the right kind for that stump and the right size. The server checks the pair against the
    //     game's own data (that tree's m_stubPrefab must be that stump), so a client cannot spawn
    //     arbitrary prefabs through this.
    //  2. REMEMBER on the server, keyed "stubHash;x;y;z" - never a ZDOID: ZDOIDs are renumbered on
    //     every world load (ZDO.Load). Felled-at is real UTC time, because ZNet.GetTime stops on an
    //     empty dedicated server unless 'Time Flows While Empty' is on. The list is a small text file
    //     per world (BepInEx/config/LetItGrow/stumps-<world>.txt, atomic write), so it survives
    //     restarts and time the server was down counts.
    //  3. REGROW on the server, from the ZDO table only - no zone has to be loaded, nobody has to be
    //     near, nothing is instantiated. A paced sweep (a few entries per frame, every few seconds)
    //     finds a due entry's stump ZDO; if a player cleared it, the entry is dropped and nothing grows
    //     (owner's rule). If a tree already stands on the spot, nothing stacks: the entry is dropped and
    //     the stump left. Otherwise the tree ZDO is created exactly as ZNetView.Awake would, and the
    //     stump ZDO destroyed (claimed first, as CropPurge does).
    //  4. PROTECT the stump: a falling or rolling log's ImpactEffect damages any IDestructible it hits
    //     (ImpactEffect.OnCollisionEnter), its own stump included - "don't want the tree kill the
    //     stump". Collisions between a tree log and a stump are skipped.
    [HarmonyPatch]
    public static class StumpRegrow
    {
        private const string FelledRpc = "LIG_StumpFelled";
        private const float SweepIntervalSeconds = 5f;
        private const int ChecksPerFrame = 25;
        private const float SaveDebounceSeconds = 10f;
        private const int MaxEntries = 100000;
        private const float StumpMatchMetres = 0.5f;
        private const float NoStackMetres = 1.5f;

        private static bool Enabled => ConfigManager.StumpRegrowEnabled != null && ConfigManager.StumpRegrowEnabled.Value;

        private struct Entry
        {
            public int StubHash;
            public Vector3 Pos;
            public Quaternion Rot;
            public Vector3 Scale;
            public int TreeHash;
            public long FelledUtcTicks;
        }

        private static readonly Dictionary<string, Entry> Entries = new Dictionary<string, Entry>();
        private static string _loadedFor;     // the file the in-memory list belongs to
        private static bool _dirty;
        private static float _dirtySince;
        private static Coroutine _sweep;

        // ---------------------------------------------------------------- prefab knowledge
        // Rebuilt per ZNetScene (one per world session), so modded trees registered late are seen.
        private static ZNetScene _indexedScene;
        private static readonly HashSet<int> StubHashes = new HashSet<int>();
        private static readonly HashSet<int> TreeHashes = new HashSet<int>();
        private static readonly Dictionary<int, int> StubOfTree = new Dictionary<int, int>();

        private static void EnsureIndex()
        {
            ZNetScene scene = ZNetScene.instance;
            if (scene == null || scene == _indexedScene) return;
            _indexedScene = scene;
            StubHashes.Clear();
            TreeHashes.Clear();
            StubOfTree.Clear();
            foreach (GameObject prefab in scene.m_prefabs)
            {
                if (prefab == null) continue;
                TreeBase tree = prefab.GetComponent<TreeBase>();
                if (tree == null) continue;
                int treeHash = prefab.name.GetStableHashCode();
                TreeHashes.Add(treeHash);
                if (tree.m_stubPrefab != null)
                {
                    int stubHash = tree.m_stubPrefab.name.GetStableHashCode();
                    StubHashes.Add(stubHash);
                    StubOfTree[treeHash] = stubHash;
                }
            }
            Plugin.Log.LogInfo($"LetItGrow: stump regrowth knows {TreeHashes.Count} tree prefab(s) and {StubHashes.Count} stump prefab(s).");
        }

        // ---------------------------------------------------------------- lifecycle
        public static void OnZNetStart()
        {
            ZRoutedRpc.instance?.Register<ZPackage>(FelledRpc, RPC_Felled);
            if (ZNet.instance != null && ZNet.instance.IsServer() && Plugin.Instance != null && _sweep == null)
            {
                _sweep = Plugin.Instance.StartCoroutine(SweepLoop());
            }
        }

        public static void OnZNetShutdown()
        {
            try
            {
                if (_sweep != null && Plugin.Instance != null) Plugin.Instance.StopCoroutine(_sweep);
                _sweep = null;
                if (_dirty) Save();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: saving the stump list at shutdown failed (non-fatal). {ex}");
            }
            Entries.Clear();
            _loadedFor = null;
            _dirty = false;
            _indexedScene = null;
        }

        // ---------------------------------------------------------------- 1. record (felling machine)
        [HarmonyPatch(typeof(TreeBase), "SpawnLog")]
        [HarmonyPostfix]
        public static void TreeBase_SpawnLog_Postfix(TreeBase __instance)
        {
            if (!Enabled || __instance == null || __instance.m_stubPrefab == null) return;
            try
            {
                ZNetView nview = __instance.GetComponent<ZNetView>();
                ZDO zdo = nview != null ? nview.GetZDO() : null;
                if (zdo == null || ZRoutedRpc.instance == null || ZNet.instance == null) return;

                Transform t = __instance.transform;
                ZPackage pkg = new ZPackage();
                pkg.Write(__instance.m_stubPrefab.name.GetStableHashCode());
                pkg.Write(t.position);
                pkg.Write(t.rotation);
                pkg.Write(t.localScale);
                pkg.Write(zdo.GetPrefab());

                if (ZNet.instance.IsServer())
                {
                    pkg.SetPos(0);
                    RPC_Felled(ZDOMan.GetSessionID(), pkg);
                }
                else
                {
                    ZRoutedRpc.instance.InvokeRoutedRPC(FelledRpc, pkg);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: recording a felled tree for stump regrowth failed (non-fatal). {ex}");
            }
        }

        // ---------------------------------------------------------------- 2. remember (server)
        private static void RPC_Felled(long sender, ZPackage pkg)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer() || !Enabled) return;
            try
            {
                int stubHash = pkg.ReadInt();
                Vector3 pos = pkg.ReadVector3();
                Quaternion rot = pkg.ReadQuaternion();
                Vector3 scale = pkg.ReadVector3();
                int treeHash = pkg.ReadInt();

                EnsureIndex();
                // Only a real tree/stump pair from the game's own data.
                if (!StubOfTree.TryGetValue(treeHash, out int expectedStub) || expectedStub != stubHash) return;
                if (!IsFinite(pos) || !IsFinite(scale)) return;
                scale = new Vector3(Mathf.Clamp(scale.x, 0.05f, 10f), Mathf.Clamp(scale.y, 0.05f, 10f), Mathf.Clamp(scale.z, 0.05f, 10f));

                EnsureLoaded();
                string key = Key(stubHash, pos);
                if (!Entries.ContainsKey(key) && Entries.Count >= MaxEntries)
                {
                    Plugin.Log.LogWarning($"LetItGrow: the stump list is full ({MaxEntries}); this stump at {pos} will not regrow.");
                    return;
                }
                Entries[key] = new Entry
                {
                    StubHash = stubHash,
                    Pos = pos,
                    Rot = rot,
                    Scale = scale,
                    TreeHash = treeHash,
                    FelledUtcTicks = DateTime.UtcNow.Ticks,
                };
                MarkDirty();
                if (ConfigManager.DebugLogging.Value)
                {
                    Plugin.Log.LogInfo($"LetItGrow: stump {PrefabName(stubHash)} at {pos} will grow back into {PrefabName(treeHash)} in {ConfigManager.StumpRegrowSeconds.Value:0}s.");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: reading a felled-tree report failed (non-fatal). {ex}");
            }
        }

        // ---------------------------------------------------------------- 3. regrow (server sweep)
        private static IEnumerator SweepLoop()
        {
            var due = new List<string>();
            while (true)
            {
                yield return new WaitForSeconds(SweepIntervalSeconds);
                if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null) continue;

                bool ok = TryCollectDue(due);
                if (ok && Enabled)
                {
                    for (int i = 0; i < due.Count; i++)
                    {
                        TryRegrow(due[i]);
                        if ((i + 1) % ChecksPerFrame == 0) yield return null;
                    }
                }
                due.Clear();

                if (_dirty && Time.realtimeSinceStartup - _dirtySince >= SaveDebounceSeconds)
                {
                    try { Save(); }
                    catch (Exception ex) { Plugin.Log.LogError($"LetItGrow: saving the stump list failed (non-fatal, retried). {ex}"); }
                }
            }
        }

        private static bool TryCollectDue(List<string> due)
        {
            try
            {
                EnsureLoaded();
                EnsureIndex();
                long now = DateTime.UtcNow.Ticks;
                long wait = TimeSpan.FromSeconds(ConfigManager.StumpRegrowSeconds.Value).Ticks;
                foreach (KeyValuePair<string, Entry> kv in Entries)
                {
                    if (now - kv.Value.FelledUtcTicks >= wait) due.Add(kv.Key);
                }
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: the stump regrowth sweep failed (non-fatal, retried). {ex}");
                return false;
            }
        }

        private static readonly List<ZDO> Scratch = new List<ZDO>();

        private static void TryRegrow(string key)
        {
            if (!Entries.TryGetValue(key, out Entry e)) return;
            try
            {
                Scratch.Clear();
                ZoneCompat.FindSector(ZoneSystem.GetZone(e.Pos), 0, 0, Scratch);

                ZDO stump = null;
                bool treeStands = false;
                for (int i = 0; i < Scratch.Count; i++)
                {
                    ZDO z = Scratch[i];
                    if (z == null || !z.IsValid()) continue;
                    int prefab = z.GetPrefab();
                    if (prefab == e.StubHash && stump == null && FlatDistance(z.GetPosition(), e.Pos) <= StumpMatchMetres)
                    {
                        stump = z;
                    }
                    else if (TreeHashes.Contains(prefab) && FlatDistance(z.GetPosition(), e.Pos) <= NoStackMetres)
                    {
                        treeStands = true;
                    }
                }
                Scratch.Clear();

                if (stump == null)
                {
                    // Cleared by someone (or never saved with the world): a cleared stump does not come back.
                    Remove(key, $"its stump at {e.Pos} is gone - nothing regrows there");
                    return;
                }
                if (treeStands)
                {
                    Remove(key, $"a tree already stands at {e.Pos} - not stacking another");
                    return;
                }

                GameObject treePrefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(e.TreeHash) : null;
                ZNetView treeView = treePrefab != null ? treePrefab.GetComponent<ZNetView>() : null;
                if (treeView == null)
                {
                    Remove(key, $"tree prefab {e.TreeHash} is not loaded any more (mod removed?)");
                    return;
                }

                // Exactly what ZNetView.Awake does for a fresh object, minus the GameObject.
                ZDO tree = ZDOMan.instance.CreateNewZDO(stump.GetPosition(), e.TreeHash);
                tree.Persistent = treeView.m_persistent;
                tree.Type = treeView.m_type;
                tree.Distant = treeView.m_distant;
                tree.SetPrefab(e.TreeHash);
                tree.SetRotation(e.Rot);
                if (treeView.m_syncInitialScale && e.Scale != Vector3.one)
                {
                    tree.Set(ZDOVars.s_scaleHash, e.Scale);
                }

                stump.SetOwner(ZDOMan.GetSessionID());
                ZDOMan.instance.DestroyZDO(stump);

                Entries.Remove(key);
                MarkDirty();
                Plugin.Log.LogInfo($"LetItGrow: a stump at {e.Pos} grew back into {treePrefab.name}.");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"LetItGrow: regrowing the stump at {e.Pos} failed (non-fatal, retried next sweep). {ex}");
            }
        }

        private static void Remove(string key, string why)
        {
            Entries.Remove(key);
            MarkDirty();
            if (ConfigManager.DebugLogging.Value) Plugin.Log.LogInfo($"LetItGrow: stump regrowth dropped one entry - {why}.");
        }

        // ---------------------------------------------------------------- 4. protect the stump
        [HarmonyPatch(typeof(ImpactEffect), nameof(ImpactEffect.OnCollisionEnter))]
        [HarmonyPrefix]
        public static bool ImpactEffect_OnCollisionEnter_Prefix(ImpactEffect __instance, Collision info)
        {
            try
            {
                if (!Enabled || info == null || info.collider == null) return true;
                if (__instance.GetComponent<TreeLog>() == null) return true;
                ZNetView hit = info.collider.GetComponentInParent<ZNetView>();
                ZDO hitZdo = hit != null ? hit.GetZDO() : null;
                if (hitZdo == null) return true;
                EnsureIndex();
                return !StubHashes.Contains(hitZdo.GetPrefab());
            }
            catch
            {
                return true; // never break vanilla physics over this
            }
        }

        // ---------------------------------------------------------------- persistence
        private static string FilePath()
        {
            World world = ZNet.World;
            if (world == null || string.IsNullOrEmpty(world.m_name)) return null;
            var safe = new StringBuilder();
            foreach (char c in world.m_name) safe.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
            return Path.Combine(Path.Combine(BepInEx.Paths.ConfigPath, "LetItGrow"), $"stumps-{safe}.txt");
        }

        private static void EnsureLoaded()
        {
            string path = FilePath();
            if (path == null || path == _loadedFor) return;
            Entries.Clear();
            _loadedFor = path;
            _dirty = false;
            if (!File.Exists(path)) return;

            int bad = 0;
            foreach (string line in File.ReadAllLines(path))
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                string[] p = line.Split(';');
                if (p.Length != 13) { bad++; continue; }
                try
                {
                    var e = new Entry
                    {
                        StubHash = int.Parse(p[0], CultureInfo.InvariantCulture),
                        Pos = new Vector3(F(p[1]), F(p[2]), F(p[3])),
                        Rot = new Quaternion(F(p[4]), F(p[5]), F(p[6]), F(p[7])),
                        Scale = new Vector3(F(p[8]), F(p[9]), F(p[10])),
                        TreeHash = int.Parse(p[11], CultureInfo.InvariantCulture),
                        FelledUtcTicks = long.Parse(p[12], CultureInfo.InvariantCulture),
                    };
                    Entries[Key(e.StubHash, e.Pos)] = e;
                }
                catch { bad++; }
            }
            Plugin.Log.LogInfo($"LetItGrow: loaded {Entries.Count} stump(s) waiting to regrow from {Path.GetFileName(path)}" + (bad > 0 ? $" ({bad} unreadable line(s) skipped)." : "."));
        }

        private static void Save()
        {
            string path = _loadedFor;
            if (path == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var sb = new StringBuilder();
            sb.AppendLine("# LetItGrow stump regrowth: stubHash;x;y;z;rx;ry;rz;rw;sx;sy;sz;treeHash;felledUtcTicks");
            foreach (Entry e in Entries.Values)
            {
                sb.Append(e.StubHash.ToString(CultureInfo.InvariantCulture)).Append(';')
                  .Append(S(e.Pos.x)).Append(';').Append(S(e.Pos.y)).Append(';').Append(S(e.Pos.z)).Append(';')
                  .Append(S(e.Rot.x)).Append(';').Append(S(e.Rot.y)).Append(';').Append(S(e.Rot.z)).Append(';').Append(S(e.Rot.w)).Append(';')
                  .Append(S(e.Scale.x)).Append(';').Append(S(e.Scale.y)).Append(';').Append(S(e.Scale.z)).Append(';')
                  .Append(e.TreeHash.ToString(CultureInfo.InvariantCulture)).Append(';')
                  .Append(e.FelledUtcTicks.ToString(CultureInfo.InvariantCulture)).AppendLine();
            }
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, sb.ToString());
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
            _dirty = false;
        }

        private static void MarkDirty()
        {
            if (!_dirty) _dirtySince = Time.realtimeSinceStartup;
            _dirty = true;
        }

        // ---------------------------------------------------------------- helpers
        private static string Key(int stubHash, Vector3 p) =>
            string.Format(CultureInfo.InvariantCulture, "{0};{1:0.0};{2:0.0};{3:0.0}", stubHash, p.x, p.y, p.z);

        private static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        private static string S(float f) => f.ToString("R", CultureInfo.InvariantCulture);

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static bool IsFinite(Vector3 v) =>
            !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) || float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));

        private static string PrefabName(int hash)
        {
            GameObject go = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(hash) : null;
            return go != null ? go.name : hash.ToString(CultureInfo.InvariantCulture);
        }

        // ---- for the headless test hook (letitgrow stumps) ----
        public static string Describe()
        {
            EnsureLoaded();
            long now = DateTime.UtcNow.Ticks;
            double wait = ConfigManager.StumpRegrowSeconds.Value;
            int dueCount = 0;
            double soonest = double.MaxValue;
            foreach (Entry e in Entries.Values)
            {
                double left = wait - TimeSpan.FromTicks(now - e.FelledUtcTicks).TotalSeconds;
                if (left <= 0) dueCount++;
                else if (left < soonest) soonest = left;
            }
            return $"stump regrowth {(Enabled ? "on" : "OFF")}, {wait:0}s; {Entries.Count} stump(s) waiting, {dueCount} due" +
                   (soonest < double.MaxValue ? $", next in {soonest:0}s" : "") + ".";
        }
    }
}
