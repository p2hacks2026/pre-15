using UnityEngine;
using UnityEngine.Rendering;

namespace Pre15.Vfx
{
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [AddComponentMenu("Pre15/VFX/Sci-Fi Laser Effect")]
    public sealed class SciFiLaserEffect : MonoBehaviour
    {
        public enum LaserState { Danger, Safe }

        private static readonly int TintId = Shader.PropertyToID("_Tint");
        private static readonly int CoreTintId = Shader.PropertyToID("_CoreTint");
        private static readonly int ModeId = Shader.PropertyToID("_Mode");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [SerializeField] private LaserState _state = LaserState.Danger;
        [SerializeField, Min(0f), Tooltip("Play Mode で照射とランプの色を切り替える時間（秒）。0 で即時切り替え。")]
        private float _transitionDuration = 0.18f;
        [SerializeField, Tooltip("この Transform の青い Z 軸が照射方向です。未指定時は装置の真下を向きます。")]
        private Transform _emitter;

        [SerializeField, Tooltip("照射判定から除外するギミックのルート。未設定なら装置自身だけを除外する。")]
        private Transform _ignoredColliderRoot;
        [SerializeField] private Renderer _lampRenderer;
        [SerializeField, Min(0)] private int _lampMaterialIndex;
        [SerializeField] private Light _lampLight;

        [Header("Laser")]
        [SerializeField] private Material _glowMaterial;
        [SerializeField, Min(0.05f)] private float _beamLength = 6f;
        [SerializeField, Min(0.01f)] private float _beamWidth = 0.26f;
        [SerializeField, Tooltip("レーザーを受ける床や壁のレイヤーです。Trigger は無視します。")]
        private LayerMask _hitLayers = Physics.DefaultRaycastLayers;
        [SerializeField, Min(0.01f)] private float _impactDiameter = 0.95f;
        [SerializeField, Min(0f), Tooltip("着弾したColliderの表面から発光リングを浮かせる距離（m）。床モデルとColliderの高さの差を補正する。")]
        private float _impactSurfaceOffset = 0.012f;
        [SerializeField, ColorUsage(false, true)]
        private Color _beamColor = new(4.5f, 0.035f, 0.015f);
        [SerializeField, ColorUsage(false, true)]
        private Color _beamCoreColor = new(3.8f, 3.1f, 2.8f);

        [Header("Lamp")]
        [SerializeField, ColorUsage(false, true)]
        private Color _dangerLampColor = new(4f, 0.055f, 0.025f);
        [SerializeField, ColorUsage(false, true)]
        private Color _safeLampColor = new(0.03f, 2.7f, 0.46f);

        private GameObject _visualRoot;
        private LineRenderer _beam;
        private MeshRenderer _impact;
        private Mesh _impactMesh;
        private MeshRenderer _impactFlare;
        private Mesh _impactFlareMesh;
        private MaterialPropertyBlock _properties;
        private RaycastHit[] _hitBuffer;
        private Renderer _appliedLamp;
        private Light _appliedLight;
        private int _appliedLampIndex;
        private Color _previousLampEmission;
        private Color _previousLightColor;
        private bool _needsRefresh = true;
        private float _dangerAmount;

        public LaserState State => _state;

        private float TargetDangerAmount => _state == LaserState.Danger ? 1f : 0f;

        public void SetDanger() => SetState(LaserState.Danger);

        public void SetSafe() => SetState(LaserState.Safe);

        public void SetState(LaserState nextState)
        {
            _state = nextState;
            _needsRefresh = true;
            if (isActiveAndEnabled && gameObject.scene.IsValid())
                Refresh();
        }

        private void OnEnable()
        {
            _dangerAmount = TargetDangerAmount;
            _needsRefresh = true;
        }

        private void OnValidate()
        {
            _needsRefresh = true;
        }

        private void Update()
        {
            if (!gameObject.scene.IsValid())
                return;

            if (_needsRefresh)
            {
                Refresh();
                return;
            }

            float target = TargetDangerAmount;
            if (_dangerAmount != target)
            {
                float step = _transitionDuration > 0f ? Time.deltaTime / _transitionDuration : 1f;
                _dangerAmount = Mathf.MoveTowards(_dangerAmount, target, step);
                ApplyAppearance();
            }

            if (_visualRoot != null && _visualRoot.activeSelf)
                UpdateBeam();
        }

        private void OnDisable()
        {
            RestoreLamp();
            if (_visualRoot != null)
            {
                _visualRoot.SetActive(false);
                DestroyVisual(_visualRoot);
            }
            if (_impactMesh != null)
                DestroyVisual(_impactMesh);
            if (_impactFlareMesh != null)
                DestroyVisual(_impactFlareMesh);

            _visualRoot = null;
            _beam = null;
            _impact = null;
            _impactMesh = null;
            _impactFlare = null;
            _impactFlareMesh = null;
        }

        private void Refresh()
        {
            _needsRefresh = false;
            if (!Application.IsPlaying(gameObject) || _transitionDuration <= 0f)
                _dangerAmount = TargetDangerAmount;

            BindLamp();
            ApplyAppearance();
            if (_visualRoot != null && _visualRoot.activeSelf)
                UpdateBeam();
        }

        private void ApplyAppearance()
        {
            float power = Mathf.SmoothStep(0f, 1f, _dangerAmount);
            ApplyLampColor(Color.Lerp(_safeLampColor, _dangerLampColor, power));

            bool isFiring = power > 0f && _glowMaterial != null;
            if (!isFiring)
            {
                if (_visualRoot != null)
                    _visualRoot.SetActive(false);
                return;
            }

            if (_visualRoot == null)
                CreateVisuals();

            if (_beam.sharedMaterial != _glowMaterial)
                _beam.sharedMaterial = _glowMaterial;
            if (_impact.sharedMaterial != _glowMaterial)
                _impact.sharedMaterial = _glowMaterial;
            if (_impactFlare.sharedMaterial != _glowMaterial)
                _impactFlare.sharedMaterial = _glowMaterial;

            SetGlow(_beam, 0f, _beamColor, _beamCoreColor, power);
            SetGlow(_impact, 1f, _beamColor, _beamCoreColor, power);
            SetGlow(_impactFlare, 2f, _beamColor, _beamCoreColor, power);
            _beam.widthMultiplier = _beamWidth * Mathf.Lerp(0.35f, 1f, power);
            if (!_visualRoot.activeSelf)
                _visualRoot.SetActive(true);
        }

        private void BindLamp()
        {
            RestoreLamp();

            if (_lampLight != null)
            {
                _appliedLight = _lampLight;
                _previousLightColor = _lampLight.color;
            }

            if (_lampRenderer == null || _lampMaterialIndex < 0)
                return;

            Material[] materials = _lampRenderer.sharedMaterials;
            if (_lampMaterialIndex >= materials.Length)
                return;

            Material material = materials[_lampMaterialIndex];
            if (material == null || !material.HasProperty(EmissionColorId))
                return;

            _properties ??= new MaterialPropertyBlock();
            _lampRenderer.GetPropertyBlock(_properties, _lampMaterialIndex);
            _previousLampEmission = _properties.HasColor(EmissionColorId)
                ? _properties.GetColor(EmissionColorId)
                : material.GetColor(EmissionColorId);
            _appliedLamp = _lampRenderer;
            _appliedLampIndex = _lampMaterialIndex;
        }

        private void ApplyLampColor(Color color)
        {
            if (_appliedLight != null)
            {
                float hueScale = Mathf.Max(1f, color.maxColorComponent);
                _appliedLight.color = new Color(color.r / hueScale, color.g / hueScale, color.b / hueScale);
            }

            if (_appliedLamp != null)
            {
                _appliedLamp.GetPropertyBlock(_properties, _appliedLampIndex);
                _properties.SetColor(EmissionColorId, color);
                _appliedLamp.SetPropertyBlock(_properties, _appliedLampIndex);
            }
        }

        private void RestoreLamp()
        {
            if (_appliedLight != null)
                _appliedLight.color = _previousLightColor;
            if (_appliedLamp != null && _appliedLampIndex < _appliedLamp.sharedMaterials.Length)
            {
                _appliedLamp.GetPropertyBlock(_properties, _appliedLampIndex);
                _properties.SetColor(EmissionColorId, _previousLampEmission);
                _appliedLamp.SetPropertyBlock(_properties, _appliedLampIndex);
            }

            _appliedLight = null;
            _appliedLamp = null;
        }

        private void CreateVisuals()
        {
            _visualRoot = new GameObject("Sci-Fi Laser Visuals") { hideFlags = HideFlags.HideAndDontSave };
            _visualRoot.SetActive(false);
            _visualRoot.transform.SetParent(transform, false);
            _visualRoot.layer = gameObject.layer;

            _beam = _visualRoot.AddComponent<LineRenderer>();
            _beam.positionCount = 2;
            _beam.useWorldSpace = true;
            _beam.alignment = LineAlignment.View;
            _beam.textureMode = LineTextureMode.Stretch;
            ConfigureVisual(_beam);

            _impact = CreateGlowMesh("Surface Glow", 1, out _impactMesh);
            _impactFlare = CreateGlowMesh("Impact Flare", 2, out _impactFlareMesh);
        }

        // 初期状態でも面積を持つ四角形を生成し、UV・三角形を明示的に設定する。
        private MeshRenderer CreateGlowMesh(string objectName, int quadCount, out Mesh mesh)
        {
            var glowObject = new GameObject(objectName) { hideFlags = HideFlags.HideAndDontSave };
            glowObject.transform.SetParent(_visualRoot.transform, false);
            glowObject.layer = gameObject.layer;
            var renderer = glowObject.AddComponent<MeshRenderer>();
            ConfigureVisual(renderer);
            renderer.allowOcclusionWhenDynamic = false;
            renderer.enabled = false;

            mesh = new Mesh { name = "Sci-Fi Laser " + objectName, hideFlags = HideFlags.HideAndDontSave };
            mesh.MarkDynamic();
            var vertices = new Vector3[quadCount * 4];
            var uv = new Vector2[quadCount * 4];
            var triangles = new int[quadCount * 6];
            for (int i = 0; i < quadCount; i++)
            {
                int v = i * 4;
                int t = i * 6;
                vertices[v] = new Vector3(-0.5f, -0.5f, 0f);
                vertices[v + 1] = new Vector3(0.5f, -0.5f, 0f);
                vertices[v + 2] = new Vector3(0.5f, 0.5f, 0f);
                vertices[v + 3] = new Vector3(-0.5f, 0.5f, 0f);
                uv[v] = Vector2.zero;
                uv[v + 1] = Vector2.right;
                uv[v + 2] = Vector2.one;
                uv[v + 3] = Vector2.up;
                triangles[t] = v;
                triangles[t + 1] = v + 1;
                triangles[t + 2] = v + 2;
                triangles[t + 3] = v;
                triangles[t + 4] = v + 2;
                triangles[t + 5] = v + 3;
            }
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            glowObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            return renderer;
        }

        private static void ConfigureVisual(Renderer target)
        {
            target.shadowCastingMode = ShadowCastingMode.Off;
            target.receiveShadows = false;
            target.lightProbeUsage = LightProbeUsage.Off;
            target.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        private void SetGlow(Renderer target, float mode, Color tint, Color coreTint, float power)
        {
            tint.a *= power;
            coreTint.a *= power;
            _properties ??= new MaterialPropertyBlock();
            _properties.Clear();
            _properties.SetFloat(ModeId, mode);
            _properties.SetColor(TintId, tint);
            _properties.SetColor(CoreTintId, coreTint);
            target.SetPropertyBlock(_properties);
        }

        private void UpdateBeam()
        {
            Vector3 origin = _emitter != null ? _emitter.position : transform.position;
            Vector3 direction = _emitter != null ? _emitter.forward : -transform.up;
            var ray = new Ray(origin, direction);
            bool hasHit = TryGetImpact(ray, out RaycastHit hit);

            _beam.SetPosition(0, origin);
            // 照射判定はColliderのまま、見た目の終点を補正後の着弾位置に合わせる。
            _beam.SetPosition(1, hasHit ? GetImpactCenter(hit) : ray.GetPoint(_beamLength));
            if (hasHit)
                PlaceImpact(hit);
            _impact.enabled = hasHit;
            _impactFlare.enabled = hasHit;
        }

#if UNITY_EDITOR
        // 実際の照射と同じ判定で、着弾先のColliderと位置を確認する。
        [ContextMenu("Log Laser Impact")]
        private void LogLaserImpact()
        {
            if (!Application.IsPlaying(gameObject))
            {
                Debug.LogWarning("[レーザー] Play Mode中に着弾先を確認してください。", this);
                return;
            }

            Vector3 origin = _emitter != null ? _emitter.position : transform.position;
            Vector3 direction = _emitter != null ? _emitter.forward : -transform.up;
            var ray = new Ray(origin, direction);
            if (!TryGetImpact(ray, out RaycastHit hit))
            {
                Debug.DrawLine(origin, ray.GetPoint(_beamLength), Color.red, 5f);
                Debug.LogWarning($"[レーザー] Raycast MISS: 照射距離 {_beamLength:F3}m / レイヤーマスク {_hitLayers.value}", this);
                return;
            }

            Vector3 impactCenter = GetImpactCenter(hit);
            Debug.DrawLine(origin, hit.point, Color.green, 5f);
            Debug.DrawLine(hit.point, impactCenter, Color.cyan, 5f);
            Debug.Log($"[レーザー] Raycast HIT: {hit.collider.name} / 着弾座標 {hit.point.ToString("F3")} / " +
                $"距離 {hit.distance:F3}m / 法線 {hit.normal.ToString("F3")} / 発光位置 {impactCenter.ToString("F3")} / " +
                $"オフセット {_impactSurfaceOffset:F3}m / 状態 {_state}", this);
        }
#endif

        private bool TryGetImpact(Ray ray, out RaycastHit hit)
        {
            if (!Physics.Raycast(ray, out hit, _beamLength, _hitLayers, QueryTriggerInteraction.Ignore))
                return false;
            if (!IsDeviceCollider(hit.collider))
                return true;

            // 装置やギミック自身に当たった場合は、奥にある一番近い接地面を探す。
            _hitBuffer ??= new RaycastHit[12];
            int count = Physics.RaycastNonAlloc(ray, _hitBuffer, _beamLength, _hitLayers, QueryTriggerInteraction.Ignore);
            RaycastHit[] candidates = _hitBuffer;
            if (count == _hitBuffer.Length)
            {
                candidates = Physics.RaycastAll(ray, _beamLength, _hitLayers, QueryTriggerInteraction.Ignore);
                count = candidates.Length;
            }

            float closest = float.PositiveInfinity;
            for (int index = 0; index < count; index++)
            {
                RaycastHit candidate = candidates[index];
                if (candidate.distance >= closest || IsDeviceCollider(candidate.collider))
                    continue;
                closest = candidate.distance;
                hit = candidate;
            }
            return closest < float.PositiveInfinity;
        }

        private bool IsDeviceCollider(Collider candidate)
        {
            return candidate.transform.IsChildOf(transform) ||
                (_ignoredColliderRoot != null && candidate.transform.IsChildOf(_ignoredColliderRoot));
        }

        private readonly Vector3[] _impactVertices = new Vector3[4];
        private readonly Vector3[] _flareVertices = new Vector3[8];

        private Vector3 GetImpactCenter(RaycastHit hit)
        {
            return hit.point + hit.normal * _impactSurfaceOffset;
        }

        private void PlaceImpact(RaycastHit hit)
        {
            // ワールド座標から頂点を作り、親の非均一スケールの影響を避ける。
            Vector3 normal = hit.normal;
            Vector3 reference = Mathf.Abs(normal.y) < 0.95f ? Vector3.up : Vector3.right;
            Vector3 tangent = Vector3.Cross(normal, reference).normalized;
            Vector3 bitangent = Vector3.Cross(normal, tangent);
            float halfDiameter = _impactDiameter * 0.5f;
            Vector3 center = GetImpactCenter(hit);

            WriteQuad(_impactVertices, 0, _impact.transform, center,
                tangent * halfDiameter, bitangent * halfDiameter);
            _impactMesh.SetVertices(_impactVertices);
            _impactMesh.RecalculateBounds();

            // 床面と直交する2枚の発光面。横視点でも着弾を確認できる。
            float halfHeight = _impactDiameter * 0.22f;
            Vector3 flareCenter = center + normal * halfHeight;
            Vector3 flareUp = normal * halfHeight;
            WriteQuad(_flareVertices, 0, _impactFlare.transform, flareCenter,
                tangent * halfDiameter, flareUp);
            WriteQuad(_flareVertices, 4, _impactFlare.transform, flareCenter,
                bitangent * halfDiameter, flareUp);
            _impactFlareMesh.SetVertices(_flareVertices);
            _impactFlareMesh.RecalculateBounds();
        }

        private static void WriteQuad(Vector3[] vertices, int index, Transform surface,
            Vector3 center, Vector3 halfRight, Vector3 halfUp)
        {
            vertices[index] = surface.InverseTransformPoint(center - halfRight - halfUp);
            vertices[index + 1] = surface.InverseTransformPoint(center + halfRight - halfUp);
            vertices[index + 2] = surface.InverseTransformPoint(center + halfRight + halfUp);
            vertices[index + 3] = surface.InverseTransformPoint(center - halfRight + halfUp);
        }

        private void DestroyVisual(Object visual)
        {
            if (Application.IsPlaying(gameObject))
                Destroy(visual);
            else
                DestroyImmediate(visual);
        }
    }
}
