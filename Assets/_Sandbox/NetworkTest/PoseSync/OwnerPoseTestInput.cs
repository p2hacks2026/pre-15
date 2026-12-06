using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(NetworkObject), typeof(NetworkTransform))]
public sealed class OwnerPoseTestInput : NetworkBehaviour
{
    private const float MoveSpeed = 3f;
    private const float TurnSpeed = 120f;

    private NetworkTransform _networkTransform;

    private void Awake()
    {
        _networkTransform = GetComponent<NetworkTransform>();
    }

    private void Update()
    {
        var keyboard = Keyboard.current;
        if (!IsSpawned || !IsOwner || !Application.isFocused || keyboard == null ||
            _networkTransform.AuthorityMode != NetworkTransform.AuthorityModes.Owner || !_networkTransform.CanCommitToTransform)
        {
            return;
        }

        var x = (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
        var y = (keyboard.rKey.isPressed ? 1f : 0f) - (keyboard.fKey.isPressed ? 1f : 0f);
        var z = (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
        var turn = (keyboard.eKey.isPressed ? 1f : 0f) - (keyboard.qKey.isPressed ? 1f : 0f);

        if (x == 0f && y == 0f && z == 0f && turn == 0f)
        {
            return;
        }

        var horizontal = Vector3.ClampMagnitude(new Vector3(x, 0f, z), 1f);
        var displacement = (horizontal + Vector3.up * y) * (MoveSpeed * Time.deltaTime);
        var rotation = Quaternion.AngleAxis(turn * TurnSpeed * Time.deltaTime, Vector3.up) * transform.rotation;
        transform.SetPositionAndRotation(transform.position + displacement, rotation);
    }
}
