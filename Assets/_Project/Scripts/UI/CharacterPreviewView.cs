using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>ゲームプレイから独立した主人公モデルのプレビュー。専用カメラと一時RTのみを使用する。</summary>
public sealed class CharacterPreviewView : MonoBehaviour
{
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int IsRunningId = Animator.StringToHash("IsRunning");
    [SerializeField] private GameObject _model;
    [SerializeField] private RuntimeAnimatorController _controller;
    [SerializeField] private Material[] _colorMaterials;
    [SerializeField] private RawImage[] _slots;
    [SerializeField] private bool _titlePreview;
    [SerializeField] private bool _running;
    [SerializeField] private Vector3 _viewDirection = new Vector3(0.35f, 0.10f, -1f);
    [SerializeField, Range(1f, 2f)] private float _padding = 1.06f;
    private GameObject _previewRoot;
    private GameObject[] _models;
    private RenderTexture[] _textures;
    private Color[] _colors;
    private bool[] _occupied;

    private void OnEnable()
    {
        if (_slots == null || _model == null) return;
        EnsureState();
        if (_titlePreview)
        {
            var leader = FindAnyObjectByType<LeaderSwitch>();
            for (int i = 0; i < _slots.Length; i++)
            {
                Color color = Color.white;
                bool occupied = leader != null && leader.TryGetColorEntry(i, out color, out _);
                _colors[i] = occupied ? color : Color.white;
                _occupied[i] = true;
            }
        }
        CreatePreviews();
        for (int i = 0; i < _slots.Length; i++) ApplySlot(i);
    }

    private void OnDisable() => Release();
    private void OnDestroy() => Release();

    private void EnsureState()
    {
        if (_colors != null && _colors.Length == _slots.Length) return;
        _colors = new Color[_slots.Length];
        _occupied = new bool[_slots.Length];
        for (int i = 0; i < _colors.Length; i++) _colors[i] = Color.white;
    }

    public void SetMember(int slot, Color color, bool occupied)
    {
        if (_slots == null || slot < 0 || slot >= _slots.Length) return;
        EnsureState();
        if (_colors[slot] == color && _occupied[slot] == occupied) return;
        _colors[slot] = color;
        _occupied[slot] = occupied;
        ApplySlot(slot);
    }

    public void SetRunning(bool isRunning)
    {
        _running = isRunning;
        if (_models == null) return;
        foreach (var model in _models) if (model != null) ApplyAnimation(model);
    }

    private void CreatePreviews()
    {
        if (_previewRoot != null) return;
        _previewRoot = new GameObject("TemporaryUICharacterPreview");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(_previewRoot, gameObject.scene);
        // 本番の描画・追跡・衝突に関わらない遠隔位置。専用カメラのみで描画する。
        _previewRoot.transform.position = new Vector3(0f, -5000f, _titlePreview ? -100f : 100f);
        _models = new GameObject[_slots.Length];
        _textures = new RenderTexture[_slots.Length];
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i] == null) continue;
            var holder = new GameObject("PreviewSlot" + i);
            holder.transform.SetParent(_previewRoot.transform, false);
            holder.transform.localPosition = Vector3.right * (i * 100f);
            var model = Instantiate(_model, holder.transform, false);
            model.transform.localPosition = Vector3.zero;
            foreach (var t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 30;
            foreach (var collider in model.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            foreach (var body in model.GetComponentsInChildren<Rigidbody>(true)) { body.isKinematic = true; body.detectCollisions = false; }
            _models[i] = model;
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
            var animator = model.GetComponentInChildren<Animator>(true);
            if (animator != null)
            {
                if (_controller != null) animator.runtimeAnimatorController = _controller;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }
            ApplyAnimation(model);
            Bounds bounds = new Bounds(model.transform.position, Vector3.one);
            bool hasBounds = false;
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer is SkinnedMeshRenderer skin) skin.updateWhenOffscreen = true;
                if (!hasBounds) { bounds = renderer.bounds; hasBounds = true; }
                else bounds.Encapsulate(renderer.bounds);
            }
            float radius = Mathf.Max(0.15f, bounds.extents.magnitude);
            var cameraObject = new GameObject("PreviewCamera", typeof(Camera));
            cameraObject.transform.SetParent(holder.transform, false);
            var camera = cameraObject.GetComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.cullingMask = 1 << 30;
            camera.orthographic = true;
            camera.orthographicSize = radius * _padding;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = radius * 8f + 1f;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            Vector3 direction = _viewDirection.sqrMagnitude > 0.001f ? _viewDirection.normalized : Vector3.back;
            camera.transform.position = bounds.center + direction * (radius * 4f + 0.5f);
            camera.transform.LookAt(bounds.center);
            // AABBの8頂点をカメラの横・縦方向へ投影して、モデルが画面を占める割合を揃える。
            float halfWidth = 0f, halfHeight = 0f;
            for (int x = -1; x <= 1; x += 2)
            for (int y = -1; y <= 1; y += 2)
            for (int z = -1; z <= 1; z += 2)
            {
                var corner = Vector3.Scale(bounds.extents, new Vector3(x, y, z));
                halfWidth = Mathf.Max(halfWidth, Mathf.Abs(Vector3.Dot(corner, camera.transform.right)));
                halfHeight = Mathf.Max(halfHeight, Mathf.Abs(Vector3.Dot(corner, camera.transform.up)));
            }
            camera.aspect = 0.75f;
            camera.orthographicSize = Mathf.Max(0.1f, Mathf.Max(halfHeight, halfWidth / camera.aspect)) * _padding;
            var texture = new RenderTexture(576, 768, 24, RenderTextureFormat.ARGB32);
            texture.name = "TemporaryUICharacter" + i;
            texture.Create();
            _textures[i] = texture;
            camera.targetTexture = texture;
            _slots[i].texture = texture;
            camera.enabled = true;
            // 遠隔位置のポイントライトに限定し、本番のメインライト選択を変えない。
            var lightObject = new GameObject("PreviewLight", typeof(Light));
            lightObject.transform.SetParent(holder.transform, false);
            lightObject.transform.position = bounds.center + (direction + Vector3.up * 0.6f) * radius * 2.5f;
            var light = lightObject.GetComponent<Light>();
            light.type = LightType.Point;
            light.cullingMask = 1 << 30;
            light.range = radius * 8f;
            light.intensity = 4f;
            light.color = new Color(0.88f, 0.95f, 1f);
            light.shadows = LightShadows.None;
        }
    }

    private void ApplyAnimation(GameObject model)
    {
        var animator = model.GetComponentInChildren<Animator>(true);
        if (animator == null || animator.runtimeAnimatorController == null) return;
        foreach (var parameter in animator.parameters)
            if (parameter.nameHash == IsRunningId && parameter.type == AnimatorControllerParameterType.Bool)
            { animator.SetBool(IsRunningId, _running); break; }
    }

    private void ApplySlot(int slot)
    {
        if (_models == null || _models[slot] == null) return;
        bool occupied = _occupied[slot];
        _models[slot].SetActive(occupied);
        if (_slots[slot] != null) _slots[slot].enabled = occupied;
        var parent = _models[slot].transform.parent;
        if (parent != null)
        {
            foreach (var camera in parent.GetComponentsInChildren<Camera>(true)) camera.enabled = occupied;
            foreach (var light in parent.GetComponentsInChildren<Light>(true)) light.enabled = occupied;
        }
        if (!occupied) return;
        var block = new MaterialPropertyBlock();
        foreach (var renderer in _models[slot].GetComponentsInChildren<Renderer>(true))
        {
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                var material = materials[i];
                if (material == null || _colorMaterials == null || Array.IndexOf(_colorMaterials, material) < 0) continue;
                block.Clear();
                renderer.GetPropertyBlock(block, i);
                if (material.HasProperty(BaseColorId)) block.SetColor(BaseColorId, _colors[slot]);
                if (material.HasProperty(ColorId)) block.SetColor(ColorId, _colors[slot]);
                renderer.SetPropertyBlock(block, i);
            }
        }
    }

    private void Release()
    {
        if (_previewRoot != null)
        {
            _previewRoot.SetActive(false);
            Destroy(_previewRoot);
            _previewRoot = null;
        }
        if (_slots != null) foreach (var slot in _slots) if (slot != null) slot.texture = null;
        if (_textures != null)
            foreach (var texture in _textures)
                if (texture != null) { texture.Release(); Destroy(texture); }
        _models = null;
        _textures = null;
    }
}
