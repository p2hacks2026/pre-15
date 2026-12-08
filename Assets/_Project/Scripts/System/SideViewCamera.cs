using UnityEngine;

/// <summary>
/// 横視点カメラ（ビュー）。列の中心の横（-Z側）に固定し、列の中心へ向ける。追いかけない。
/// </summary>
public class SideViewCamera : MonoBehaviour
{
    [Tooltip("映す列")]
    [SerializeField] private RunnerTrain _train;
    [Tooltip("列の中心から見たカメラの位置（横10m・上3m）")]
    [SerializeField] private Vector3 _offset = new Vector3(0f, 3f, -10f);

    private void LateUpdate()
    {
        if (_train == null)
        {
            return;
        }

        Vector3 center = _train.CenterPosition;
        transform.position = center + _offset;
        transform.LookAt(center);
    }
}
