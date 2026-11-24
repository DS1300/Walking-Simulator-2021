using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class PickupPlayerCollision : MonoBehaviour
{
    public bool passThroughPlayer = true;
    readonly List<Collider[]> ignored = new List<Collider[]>();

    void Start() { Apply(); }
    void OnEnable() { Apply(); }

    public void Apply()
    {
        if (!passThroughPlayer || ignored.Count > 0) return;
        foreach (var player in FindObjectsOfType<GrabRotate>())
            foreach (var part in GetComponentsInChildren<Collider>())
                foreach (var target in player.GetComponentsInChildren<Collider>())
                    if (part != target && !Physics.GetIgnoreCollision(part, target))
                    {
                        Physics.IgnoreCollision(part, target, true);
                        ignored.Add(new Collider[] { part, target });
                    }
    }

    public static bool AllowsPassage(Rigidbody body)
    {
        var setting = body ? body.GetComponent<PickupPlayerCollision>() : null;
        return setting && setting.enabled && setting.passThroughPlayer;
    }

    void OnDisable()
    {
        foreach (var pair in ignored)
            if (pair[0] && pair[1]) Physics.IgnoreCollision(pair[0], pair[1], false);
        ignored.Clear();
    }
}
