using UnityEngine;
using UnityEngine.UI;

/// <summary>メニュー専用の廊下。ゲーム中の人物・化け物・扉は一切描画しない。</summary>
public sealed class MenuBackdropView : MonoBehaviour
{
    [SerializeField] private GameObject _corridor;
    [SerializeField] private RawImage _image;
    [SerializeField] private bool _isLobby;
    private GameObject _root;
    private RenderTexture _texture;

    private void OnEnable()
    {
        if (_corridor == null || _image == null || _root != null) return;
        _root = new GameObject("MenuBackdrop");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(_root, gameObject.scene);
        _root.transform.position = new Vector3(0f, -5200f, 0f);
        // 本番Prefabの見た目の子だけ複製する。ゲームロジックや衝突には参加しない。
        var visual = Instantiate(_corridor, _root.transform, false);
        visual.transform.localPosition = _corridor.transform.localPosition;
        visual.transform.localRotation = _corridor.transform.localRotation;
        visual.transform.localScale = _corridor.transform.localScale;
        foreach (var item in visual.GetComponentsInChildren<Transform>(true)) item.gameObject.layer = 29;
        foreach (var collider in visual.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
        foreach (var renderer in visual.GetComponentsInChildren<Renderer>(true))
        {
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        var cameraObject = new GameObject("BackdropCamera", typeof(Camera));
        cameraObject.transform.SetParent(_root.transform, false);
        cameraObject.transform.localPosition = new Vector3(9.8f, 3.25f, -12f);
        cameraObject.transform.LookAt(_root.transform.TransformPoint(new Vector3(9.8f, 2.1f, 0f)));
        var camera = cameraObject.GetComponent<Camera>();
        camera.cullingMask = 1 << 29;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.025f, 0.055f, 0.085f);
        camera.fieldOfView = 36f;
        camera.nearClipPlane = 0.1f;
        camera.farClipPlane = 45f;
        camera.allowHDR = false;
        camera.allowMSAA = false;
        camera.depth = -20f;
        _texture = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
        _texture.name = "MenuBackdrop";
        _texture.Create();
        camera.targetTexture = _texture;
        _image.texture = _texture;
        _image.color = _isLobby ? new Color(0.39f, 0.34f, 0.58f, 1f) : new Color(0.40f, 0.63f, 0.74f, 1f);
        AddLight(new Vector3(5f, 3f, -3f), _isLobby ? new Color(0.55f, 0.30f, 0.95f) : new Color(0.36f, 0.9f, 1f));
        AddLight(new Vector3(14f, 3f, -4f), new Color(0.55f, 0.86f, 1f));
    }

    private void AddLight(Vector3 position, Color color)
    {
        var go = new GameObject("BackdropLight", typeof(Light));
        go.transform.SetParent(_root.transform, false);
        go.transform.localPosition = position;
        var light = go.GetComponent<Light>();
        light.type = LightType.Point;
        light.cullingMask = 1 << 29;
        light.range = 13f;
        light.intensity = 3.5f;
        light.color = color;
        light.shadows = LightShadows.None;
    }

    private void OnDisable() => Release();
    private void OnDestroy() => Release();

    private void Release()
    {
        if (_image != null) _image.texture = null;
        if (_root != null) { _root.SetActive(false); Destroy(_root); _root = null; }
        if (_texture != null) { _texture.Release(); Destroy(_texture); _texture = null; }
    }
}
