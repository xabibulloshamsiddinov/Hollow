using UnityEngine;

namespace Hallow.Util
{
    /// <summary>Plays a tree's looping wind clip (the model's own morph animation) from a random point
    /// and at a slightly random speed, so the trees in the yard do not sway in step.</summary>
    [RequireComponent(typeof(Animation))]
    public class MorphSway : MonoBehaviour
    {
        [SerializeField] float minSpeed = 0.8f;
        [SerializeField] float maxSpeed = 1.15f;

        void Start()
        {
            var anim = GetComponent<Animation>();
            var clip = anim.clip;
            if (clip == null) return;
            anim.wrapMode = WrapMode.Loop;
            anim.Play(clip.name);
            var state = anim[clip.name];
            state.time = Random.value * clip.length;
            state.speed = Random.Range(minSpeed, maxSpeed);
        }
    }
}
