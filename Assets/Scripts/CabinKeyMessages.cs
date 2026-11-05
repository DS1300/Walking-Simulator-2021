using System;
using TMPro;
using UnityEngine;

// Short on-screen messages for the cabin keys: which key was picked up and which key a locked door needs.
// Each cabin door carries a matching Roman numeral sign. Pickup is detected when the door unlocks (Key1/2/3
// enable the door's unlock trigger), so the key scripts stay unchanged.
public class CabinKeyMessages : MonoBehaviour
{
    [Serializable]
    public class CabinKey
    {
        public string numeral = "I";
        public DoorFeedback door;
        [NonSerialized] public bool unlocked;
    }

    public CabinKey[] keys;
    public TextMeshProUGUI message;
    [Tooltip("{0} = numeral.")]
    public string pickupText = "Cabin Key {0}\n<size=70%>Opens the cabin marked {0}</size>";
    [Tooltip("{0} = numeral.")]
    public string lockedText = "Locked\n<size=70%>Needs Cabin Key {0}</size>";
    [Min(0f)] public float showDuration = 3f;
    [Min(.01f)] public float fadeDuration = .4f;

    float remaining;

    void Start()
    {
        foreach (var key in keys)
            key.unlocked = key.door != null && !key.door.IsLocked;
        if (message != null) message.alpha = 0f;
    }

    void Update()
    {
        foreach (var key in keys)
        {
            if (key.door == null) continue;
            if (!key.unlocked && !key.door.IsLocked)
            {
                key.unlocked = true;
                Show(pickupText, key.numeral);
            }
            else if (key.door.IsLocked && Input.GetMouseButtonDown(0) && !PauseMenu.paused && key.door.CanInteract)
            {
                Show(lockedText, key.numeral);
            }
        }

        if (message == null) return;
        remaining -= Time.deltaTime;
        message.alpha = PauseMenu.paused ? 0f : Mathf.Clamp01(remaining / fadeDuration);
    }

    void Show(string text, string numeral)
    {
        if (message == null) return;
        message.text = string.Format(text, numeral);
        remaining = showDuration;
    }
}
