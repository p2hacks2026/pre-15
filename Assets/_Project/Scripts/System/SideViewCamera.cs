using UnityEngine;

/// <summary>
/// 横視点カメラ（ビュー）。列の中心の横（-Z側）に固定し、列の中心を基準に画面構成を調整する。
/// </summary>
public class SideViewCamera : MonoBehaviour
{
    [Tooltip("映す列")]
    [SerializeField] private RunnerTrain _train;
    [Tooltip("列の中心から見たカメラの位置（横10m・上3m）")]
    [SerializeField] private Vector3 _offset = new Vector3(0f, 3f, -10f);

    [Tooltip("列の中心から見た注視点の高さ補正（m）")]
    [SerializeField] private float _lookHeightOffset;
    [Tooltip("画面内での列の中心の水平位置（0.5が中央）")]
    [SerializeField, Range(0.25f, 0.75f)] private float _horizontalPosition = 0.5f;

    private Camera _camera;

    private void Awake()
    {
        _camera = GetComponent<Camera>();
    }

    private void LateUpdate()
    {
        if (_train == null)
        {
            return;
        }

        Vector3 center = _train.CenterPosition;
        Vector3 position = center + _offset;
        Vector3 target = center + Vector3.up * _lookHeightOffset;
        Vector3 direction = target - position;
        if (direction.sqrMagnitude < 0.0001f) return;

        Quaternion rotation = Quaternion.LookRotation(direction, Vector3.up);
        if (_camera != null)
        {
            // カメラの向きは変えず、画面の横幅に応じて横方向だけ移動する。
            float depth = Vector3.Dot(center - position, rotation * Vector3.forward);
            float halfWidth = _camera.orthographic
                ? _camera.orthographicSize * _camera.aspect
                : Mathf.Max(0f, depth) * Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * _camera.aspect;
            float shift = (Mathf.Clamp(_horizontalPosition, 0.25f, 0.75f) - 0.5f) * 2f * halfWidth;
            position -= rotation * Vector3.right * shift;
        }
        transform.SetPositionAndRotation(position, rotation);
    }
}
