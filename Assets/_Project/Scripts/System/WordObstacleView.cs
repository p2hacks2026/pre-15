using TMPro;
using UnityEngine;

/// <summary>
/// 言葉と担当色の障害物の見た目（ビュー）。言葉を担当色で表示し、開いたら扉を上へ動かして当たり判定を切る。
/// 判定は WordObstacle が行う。
/// </summary>
[RequireComponent(typeof(WordObstacle))]
public class WordObstacleView : MonoBehaviour
{
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    [Header("設定")]
    [Tooltip("開いたとき、扉が上がる高さ（m）")]
    [SerializeField, Min(0f)] private float _openHeight = 3f;
    [Tooltip("開く動きの時間（秒）")]
    [SerializeField, Min(0f)] private float _openSeconds = 0.5f;

    [Header("参照")]
    [Tooltip("言葉を出す文字（3D）")]
    [SerializeField] private TMP_Text _label;
    [Tooltip("扉の見た目。空なら自分のレンダラー")]
    [SerializeField] private Renderer _doorRenderer;
    [Tooltip("上へ動かす扉。空なら自分のTransform")]
    [SerializeField] private Transform _door;

    private WordObstacle _obstacle;
    private float _elapsed;
    private float _startY;
    private Collider[] _colliders;
    private bool[] _initialColliderStates;

    private void Awake()
    {
        _obstacle = GetComponent<WordObstacle>();
        if (_door == null)
        {
            _door = transform;
        }

        if (_doorRenderer == null)
        {
            _doorRenderer = GetComponent<Renderer>();
        }

        _startY = _door.localPosition.y;
        _colliders = GetComponentsInChildren<Collider>(true);
        _initialColliderStates = new bool[_colliders.Length];
        for (int i = 0; i < _colliders.Length; i++) _initialColliderStates[i] = _colliders[i].enabled;
        _obstacle.Opened += HandleOpened;
        _obstacle.ViewReset += ResetView;
        if (_obstacle.IsNetworkControlled)
        {
            // 通信検証の障害物はStage直下に置き、道上の位置から表示位置を決める。
            Vector3 position = transform.localPosition;
            position.x = _obstacle.TrackPosition;
            transform.localPosition = position;
        }
        ApplyLook();
        enabled = false;
    }

    private void OnDestroy()
    {
        if (_obstacle != null)
        {
            _obstacle.Opened -= HandleOpened;
            _obstacle.ViewReset -= ResetView;
        }
    }

    private void Update()
    {
        _elapsed += Time.deltaTime;
        float t = _openSeconds <= 0f ? 1f : Mathf.Clamp01(_elapsed / _openSeconds);
        Vector3 position = _door.localPosition;
        position.y = _startY + _openHeight * Mathf.SmoothStep(0f, 1f, t);
        _door.localPosition = position;

        if (t >= 1f)
        {
            enabled = false;
        }
    }

    private void ApplyLook()
    {
        if (_label != null)
        {
            _label.text = _obstacle.Word;
            _label.color = _obstacle.RequiredColor;
        }

        if (_doorRenderer != null)
        {
            var block = new MaterialPropertyBlock();
            _doorRenderer.GetPropertyBlock(block);
            block.SetColor(BaseColorId, _obstacle.RequiredColor);
            block.SetColor(ColorId, _obstacle.RequiredColor);
            _doorRenderer.SetPropertyBlock(block);
        }
    }

    /// <summary>通信終了時、扉の見た目と当たり判定を復元する。</summary>
    public void ResetView()
    {
        if (_door == null || _colliders == null) return;
        Vector3 position = _door.localPosition;
        position.y = _startY;
        _door.localPosition = position;
        for (int i = 0; i < _colliders.Length; i++)
            if (_colliders[i] != null) _colliders[i].enabled = _initialColliderStates[i];
        _elapsed = 0f;
        enabled = false;
    }

    private void HandleOpened(WordObstacle obstacle)
    {
        foreach (Collider collider in _colliders)
        {
            if (collider != null) collider.enabled = false;
        }

        _elapsed = 0f;
        enabled = true;
    }
}
