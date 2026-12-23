using System.Collections.Generic;
using UnityEngine;
using TMPro;

public class Notes : MonoBehaviour
{
    public float RayLength = 3f;
    public Canvas note;
    public TextMeshProUGUI noteTitle;
    public TextMeshProUGUI noteBody;
    public NotePage[] pages;
    public TextMeshProUGUI counter;
    public AudioClip paperOpen;

    [Range(0f, 1f)]
    public float paperVolume = .35f;

    AudioSource audioSource;

    private readonly HashSet<int> collected = new HashSet<int>();

    public event System.Action<int, bool> NoteClosed;

    int openNoteIndex = -1;
    bool openedInWorld;

    public bool IsReading
    {
        get { return note != null && note.enabled; }
    }

    public bool IsCollected(int index)
    {
        return collected.Contains(index);
    }

    public int CollectedCount
    {
        get { return collected.Count; }
    }

    public void OpenCollectedNote(int index)
    {
        if (index >= 0 && index < pages.Length && IsCollected(index))
            ShowNote(pages[index], false);
    }

    public void CloseNote()
    {
        HideNote();
    }

    void RefreshCounter()
    {
        if (counter != null)
            counter.text = "Notes: " + collected.Count + "/" + pages.Length;
    }

    private GameObject player;
    private GameObject playerCamera;

    private readonly List<Behaviour> pausedControls =
        new List<Behaviour>();

    [System.Serializable]
    public class NotePage
    {
        public GameObject noteObject;
        [Tooltip("Optional: the note can only be read while the camera is inside this box (the collider itself stays disabled).")]
        public BoxCollider readZone;
        public string title;

        [TextArea(8, 20)]
        public string text;
    }

    void Start()
    {
        player = GameObject.Find("Player X");
        playerCamera = GameObject.Find("Main Camera");

        note.enabled = false;

        if (paperOpen == null)
            paperOpen = Resources.Load<AudioClip>("Audio/paperOpen");

        audioSource = GetComponent<AudioSource>();

        if (audioSource == null)
            audioSource = gameObject.AddComponent<AudioSource>();

        audioSource.spatialBlend = 0f;

        RefreshCounter();
    }

    void Update()
    {
        if (note.enabled)
        {
            if (Input.GetKeyDown(KeyCode.E))
                HideNote();

            return;
        }

        if (Time.timeScale == 0f || Camera.main == null)
            return;

        Ray playerAim = Camera.main.ViewportPointToRay(
            new Vector3(.5f, .5f, 0)
        );

        RaycastHit hit;

        if (Input.GetMouseButtonDown(0) &&
            Physics.Raycast(
                playerAim,
                out hit,
                RayLength,
                Physics.DefaultRaycastLayers & GrabRotate.InteractionLayers))
        {
            if (!hit.collider.CompareTag("Note"))
                return;

            var page = PageOf(hit.collider);

            if (page != null && InReadZone(page))
                ShowNote(page, true);
        }
    }

    // Also used by the crosshair, so the hand only shows when a click would open the note.
    public bool CanRead(Collider noteCollider)
    {
        var page = PageOf(noteCollider);

        return page == null || InReadZone(page);
    }

    NotePage PageOf(Collider noteCollider)
    {
        foreach (var page in pages)
        {
            if (page.noteObject != null &&
                noteCollider.transform.IsChildOf(page.noteObject.transform))
                return page;
        }

        return null;
    }

    static bool InReadZone(NotePage page)
    {
        if (page.readZone == null)
            return true;

        Vector3 p =
            page.readZone.transform.InverseTransformPoint(
                Camera.main.transform.position) -
            page.readZone.center;

        Vector3 half = page.readZone.size * .5f;

        return Mathf.Abs(p.x) <= half.x &&
               Mathf.Abs(p.y) <= half.y &&
               Mathf.Abs(p.z) <= half.z;
    }

    public void LayoutNote()
    {
        RectTransform panel = noteBody.rectTransform.parent as RectTransform;

        float width = 900f;
        float textWidth = 680f;

        noteBody.fontSize = 32f;
        noteBody.lineSpacing = 2f;
        noteBody.paragraphSpacing = 14f;

        float titleHeight = noteTitle.GetPreferredValues(
            noteTitle.text,
            textWidth,
            Mathf.Infinity
        ).y;

        float bodyHeight = noteBody.GetPreferredValues(
            noteBody.text,
            textWidth,
            Mathf.Infinity
        ).y;

        foreach (var page in pages)
        {
            titleHeight = Mathf.Max(
                titleHeight,
                noteTitle.GetPreferredValues(
                    page.title,
                    textWidth,
                    Mathf.Infinity
                ).y
            );

            bodyHeight = Mathf.Max(
                bodyHeight,
                noteBody.GetPreferredValues(
                    page.text,
                    textWidth,
                    Mathf.Infinity
                ).y
            );
        }

        float height =
            145f + titleHeight + 30f + bodyHeight + 105f;

        panel.sizeDelta = new Vector2(width, height);

        PlaceNoteText(
            noteTitle.rectTransform,
            textWidth,
            titleHeight,
            145f
        );

        PlaceNoteText(
            noteBody.rectTransform,
            textWidth,
            bodyHeight,
            145f + titleHeight + 30f
        );

        foreach (var label in
            panel.GetComponentsInChildren<TextMeshProUGUI>(true))
        {
            if (label != noteTitle && label != noteBody)
            {
                PlaceNoteText(
                    label.rectTransform,
                    textWidth,
                    42f,
                    145f + titleHeight + 30f +
                    noteBody.GetPreferredValues(
                        noteBody.text,
                        textWidth,
                        Mathf.Infinity
                    ).y + 18f
                );
            }
        }
    }

    static void PlaceNoteText(
        RectTransform rect,
        float width,
        float height,
        float top)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1f);
        rect.pivot = new Vector2(.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, -top);
        rect.sizeDelta = new Vector2(width, height);
    }

    void ShowNote(NotePage page, bool inWorld)
    {
        openNoteIndex = System.Array.IndexOf(pages, page);
        openedInWorld = inWorld;

        collected.Add(openNoteIndex);

        RefreshCounter();

        noteTitle.text = page.title;
        noteBody.text = page.text;

        LayoutNote();

        note.enabled = true;

        if (paperOpen != null)
        {
            audioSource.PlayOneShot(
                paperOpen,
                paperVolume *
                WalkingSimulator.Presentation.AudioPreferences.SfxVolume
            );
        }

        PauseControl(player.GetComponent<MouseLook>());
        PauseControl(playerCamera.GetComponent<MouseLook>());
        PauseControl(player.GetComponent<CrosshairGUI>());
        PauseControl(player.GetComponent<PlayerController>());
        PauseControl(player.GetComponent<PlayerMovement>());
        PauseControl(player.GetComponent<PlayerInput>());
        PauseControl(playerCamera.GetComponent<HeadBob>());
    }

    void PauseControl(Behaviour control)
    {
        if (control == null || !control.enabled)
            return;

        pausedControls.Add(control);
        control.enabled = false;
    }

    void HideNote()
    {
        bool wasReading = IsReading;

        // Preserve the note information before triggering encounters.
        int closedIndex = openNoteIndex;
        bool wasOpenedInWorld = openedInWorld;

        note.enabled = false;

        foreach (var control in pausedControls)
        {
            if (control != null)
                control.enabled = true;
        }

        pausedControls.Clear();

        // Remove the physical note before any encounter takes control.
        // Collected notes remain available in the journal.
        if (wasReading &&
            wasOpenedInWorld &&
            closedIndex >= 0 &&
            closedIndex < pages.Length &&
            pages[closedIndex].noteObject != null)
        {
            pages[closedIndex].noteObject.SetActive(false);
        }

        // Reset the reading state before notifying encounter scripts.
        openNoteIndex = -1;
        openedInWorld = false;

        // Trigger encounters only after the note has been removed.
        if (wasReading && NoteClosed != null)
        {
            NoteClosed(closedIndex, wasOpenedInWorld);
        }
    }

    void OnDisable()
    {
        if (note != null && note.enabled)
            HideNote();
    }
}