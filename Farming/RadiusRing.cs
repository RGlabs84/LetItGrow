using System.Collections.Generic;
using UnityEngine;

namespace LetItGrow.Farming
{
    // Client-side ground outline of a Scarecrow's farm area while its panel is open - a ring for a
    // circle, the box itself for a square or rectangle (from 0.3.0; the outline comes from
    // FarmArea.Outline, the same struct the scan tests containment with, so the line drawn is the line
    // the Scarecrow farms to).
    // Stock LineRenderer through a stock particle shader (the same fallback chain TortalPortal's
    // VFX ships with - nothing custom, so it can never render pink), draped over the terrain one
    // segment at a time. Purely visual and purely local: created on panel open, destroyed on
    // close, never touches a ZDO. Tracks shape, size and rotation live, so each stepper click redraws
    // the outline as the server confirms the change.
    public class RadiusRing : MonoBehaviour
    {
        private const int Segments = 96;
        private const float Lift = 0.25f;
        private const float LineWidth = 0.15f;

        private static RadiusRing _active;

        private ScarecrowController _target;
        private LineRenderer _line;
        private FarmArea _shown;
        private bool _hasShown;
        private readonly List<Vector3> _points = new List<Vector3>();

        public static void Show(ScarecrowController target)
        {
            if (target == null || !ConfigManager.ShowRadiusRing.Value)
            {
                return;
            }
            if (_active == null)
            {
                GameObject holder = new GameObject("LetItGrow_RadiusRing");
                _active = holder.AddComponent<RadiusRing>();
                _active.Build();
            }
            _active._target = target;
            _active.Refresh(force: true);
        }

        public static void Hide()
        {
            if (_active != null)
            {
                Destroy(_active.gameObject);
                _active = null;
            }
        }

        private void Build()
        {
            _line = gameObject.AddComponent<LineRenderer>();
            _line.useWorldSpace = true;
            _line.loop = true;
            _line.widthMultiplier = LineWidth;
            _line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _line.receiveShadows = false;
            _line.material = MakeMaterial();
        }

        private static Material MakeMaterial()
        {
            Shader shader = Shader.Find("Particles/Standard Unlit")
                         ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                         ?? Shader.Find("Particles/Alpha Blended")
                         ?? Shader.Find("Sprites/Default");
            Material mat = new Material(shader);
            Color color = new Color(0.45f, 1f, 0.55f, 0.7f);
            mat.color = color;
            if (mat.HasProperty("_TintColor"))
            {
                mat.SetColor("_TintColor", color);
            }
            return mat;
        }

        private void Update()
        {
            if (_target == null)
            {
                Hide();
                return;
            }
            Refresh(force: false);
        }

        private void Refresh(bool force)
        {
            FarmArea area = _target.GetArea();
            if (!force && _hasShown && Same(area, _shown))
            {
                return;
            }
            _shown = area;
            _hasShown = true;

            area.Outline(_points, Segments);
            _line.positionCount = _points.Count;
            for (int i = 0; i < _points.Count; i++)
            {
                Vector3 point = _points[i];
                point.y = GroundY(point) + Lift;
                _line.SetPosition(i, point);
            }
        }

        private static bool Same(FarmArea a, FarmArea b) =>
            a.Shape == b.Shape
            && Mathf.Abs(a.HalfX - b.HalfX) < 0.01f
            && Mathf.Abs(a.HalfZ - b.HalfZ) < 0.01f
            && Mathf.Abs(a.Yaw - b.Yaw) < 0.01f
            && (a.Centre - b.Centre).sqrMagnitude < 0.01f;

        private static float GroundY(Vector3 point)
        {
            if (ZoneSystem.instance != null)
            {
                return ZoneSystem.instance.GetGroundHeight(point);
            }
            return point.y;
        }
    }
}
