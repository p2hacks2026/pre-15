using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(NetworkObject))]
public sealed class PlayerOwnershipProbe : NetworkBehaviour
{
    internal int LocalPressCount { get; private set; }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        LocalPressCount = 0;
    }

    private void Update()
    {
        var keyboard = Keyboard.current;
        if (IsSpawned && IsOwner && Application.isFocused && keyboard != null && keyboard.pKey.wasPressedThisFrame)
        {
            LocalPressCount++;
        }
    }
}
