using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class CrosshairGUI : MonoBehaviour
{
    public Texture2D m_crosshairTexture;
    public Texture2D m_useTexture;
    public Texture2D m_lockTexture;
    private bool locked;
    public float RayLength = 3f;

    public bool m_DefaultReticle;
    public bool m_UseReticle;
    public bool m_ShowCursor = false;

    private bool m_bIsCrosshairVisible = true;
    private Rect m_crosshairRect;
    private Ray playerAim;
    private Camera playerCam;
    private TowerShadowEncounter towerEncounter;
    private GrabRotate grab;
    private Notes notes;

    void Update()
    {
        playerCam = Camera.main;
        if (playerCam == null) return;
        Ray playerAim = playerCam.GetComponent<Camera>().ViewportPointToRay(new Vector3(0.5f, 0.5f, 0));
        RaycastHit hit;
        locked = false;
        m_DefaultReticle = true;
        m_UseReticle = false;

        if (Physics.Raycast(playerAim, out hit, RayLength, Physics.DefaultRaycastLayers & GrabRotate.InteractionLayers))
        {
            if (hit.collider.gameObject.tag == "Interact")
            {
                m_DefaultReticle = false;
                m_UseReticle = true;
            }
            if (hit.collider.gameObject.tag == "Note" && (notes == null || notes.CanRead(hit.collider)))
            {
                m_DefaultReticle = false;
                m_UseReticle = true;
            }
            if (hit.collider.gameObject.tag == "Door" && hit.collider.GetComponentInParent<DoorFeedback>() == null)
            {
                m_DefaultReticle = false;
                m_UseReticle = true;
            }

            if (hit.collider.gameObject.tag == "Key")
            {
                m_DefaultReticle = false;
                m_UseReticle = true;
            }

            if (hit.collider.gameObject.tag == "Key2")
            {
                m_DefaultReticle = false;
                m_UseReticle = true;
            }

            if (hit.collider.gameObject.tag == "Key3")
            {
                m_DefaultReticle = false;
                m_UseReticle = true;
            }

            if (hit.collider.gameObject.tag == "Lever")
            {
                m_DefaultReticle = false;
                m_UseReticle = true;
            }

            if (hit.collider.gameObject.tag == "Bible")
            {
                m_DefaultReticle = false;
                m_UseReticle = true;
            }
        }
        else
        {
            m_DefaultReticle = true;
            m_UseReticle = false;
        }
        if (hit.collider != null)
        {
            Bible2 fountain = hit.collider.GetComponentInParent<Bible2>();
            if (fountain != null)
            {
                m_DefaultReticle = !fountain.CanInteract;
                m_UseReticle = fountain.CanInteract;
            }
            CoffinJumpscare coffin = CoffinJumpscare.Targeted(hit.collider);
            if (coffin != null)
            {
                bool canOpen = coffin.CanInteract && hit.distance <= coffin.interactDistance;
                m_DefaultReticle = !canOpen;
                m_UseReticle = canOpen;
            }
            OpenableCoffin openable = OpenableCoffin.Targeted(hit.collider);
            if (openable != null)
            {
                bool canOpen = openable.CanInteract && hit.distance <= openable.interactDistance;
                m_DefaultReticle = !canOpen;
                m_UseReticle = canOpen;
            }
        }
        RaycastHit doorHit;
        if (Physics.Raycast(playerAim, out doorHit, RayLength, GrabRotate.InteractionLayers, QueryTriggerInteraction.Ignore))
        {
            var door = doorHit.collider.GetComponentInParent<DoorFeedback>();
            if (door != null)
            {
                bool available = door.CanInteract;
                locked = available && door.IsLocked;
                m_DefaultReticle = !available;
                m_UseReticle = available && !locked;
            }
        }
        /*
    if(!m_ShowCursor){
        Cursor.visible = (false);
        Cursor.lockState = CursorLockMode.Locked;			
    }else{
        Cursor.visible = (true);
        Cursor.lockState = CursorLockMode.None;						
    }
    */
       
    }

    void OnEnable()
    {
        Update();
    }

    void Awake()
    {
        towerEncounter = FindObjectOfType<TowerShadowEncounter>();
        grab = FindObjectOfType<GrabRotate>();
        notes = FindObjectOfType<Notes>();
        if (m_DefaultReticle)
        {
            m_crosshairRect = new Rect((Screen.width - m_crosshairTexture.width) / 2,
                                  (Screen.height - m_crosshairTexture.height) / 2,
                                  m_crosshairTexture.width,
                                  m_crosshairTexture.height);
        }

        if (m_UseReticle)
        {
            m_crosshairRect = new Rect((Screen.width - m_useTexture.width) / 2,
                                  (Screen.height - m_useTexture.height) / 2,
                                  m_useTexture.width,
                                  m_useTexture.height);
        }
     
    }

    void OnGUI()
    {
        if (Time.timeScale == 0f || ShadowEncounterView.InUse ||
            (towerEncounter != null && towerEncounter.ControlsCamera)) return;
        // No crosshair while an object is held: it would only cover the object.
        if (grab != null && grab.IsHolding) return;
        m_crosshairRect.x = (Screen.width - m_crosshairRect.width) / 2;
        m_crosshairRect.y = (Screen.height - m_crosshairRect.height) / 2;
        if (locked && m_lockTexture != null)
        {
            GUI.DrawTexture(m_crosshairRect, m_lockTexture);
            return;
        }
        if (m_bIsCrosshairVisible)
            if (m_DefaultReticle)
            {
                GUI.DrawTexture(m_crosshairRect, m_crosshairTexture);
            }
        if (m_UseReticle)
        {
            GUI.DrawTexture(m_crosshairRect, m_useTexture);
        }
    }
}
