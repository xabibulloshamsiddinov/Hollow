using Hallow.Player;
using UnityEngine;

namespace Hallow.Util
{
    /// <summary>Scene camera used until the local player exists (and after it leaves);
    /// slowly circles the university so the screen is never black.</summary>
    [RequireComponent(typeof(Camera))]
    public class OverviewCamera : MonoBehaviour
    {
        [SerializeField] Vector3 centre = new(0f, 6f, 0f);
        [SerializeField] float radius = 48f;
        [SerializeField] float height = 22f;
        [SerializeField] float degreesPerSecond = 4f;

        Camera cam;
        AudioListener listener;
        float angle = 200f;

        void Awake()
        {
            cam = GetComponent<Camera>();
            listener = GetComponent<AudioListener>();
        }

        void LateUpdate()
        {
            bool playerCam = PlayerController.Local != null && PlayerController.Local.Cam != null &&
                             PlayerController.Local.Cam.enabled;
            cam.enabled = !playerCam;
            if (listener != null) listener.enabled = !playerCam;
            if (playerCam) return;
            angle += degreesPerSecond * Time.unscaledDeltaTime;
            float a = angle * Mathf.Deg2Rad;
            transform.position = centre + new Vector3(Mathf.Sin(a) * radius, height, Mathf.Cos(a) * radius);
            transform.LookAt(centre);
        }
    }
}
