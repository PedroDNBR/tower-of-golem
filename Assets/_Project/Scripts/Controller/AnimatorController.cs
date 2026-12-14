using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace TW
{
    public class AnimatorController : NetworkBehaviour
    {
        private static readonly int IsBusyHash = Animator.StringToHash(Constants.isBusyString);
        private static readonly int HorizontalHash = Animator.StringToHash(Constants.horizontalString);
        private static readonly int VerticalHash = Animator.StringToHash(Constants.verticalString);
        private static readonly int RotatingHash = Animator.StringToHash(Constants.rotatingString);

        protected Animator animator;
        protected NavMeshAgent agent;

        [HideInInspector]
        public bool canRotate = true;
        [HideInInspector]
        public bool isBusy;

        public NavMeshAgent Agent { set => agent = value; }
        public Animator Animator { get => animator; }

        private void OnEnable() => animator = GetComponent<Animator>();

        public void Init()
        {
            animator = GetComponent<Animator>();
            animator.applyRootMotion = true;
        }

        private void Update()
        {
            if (!IsServer || animator == null) return;

            isBusy = GetIsBusyBool();
            animator.applyRootMotion = isBusy;
        }

        public void SetMovementValue(float horizontal, float vertical)
        {
            if (!IsServer) return;

            animator.SetFloat(HorizontalHash, horizontal);
            animator.SetFloat(VerticalHash, vertical);
        }

        public void SetRotationValue(float rotation)
        {
            if (!IsServer) return;
            animator.SetFloat(RotatingHash, rotation);
        }

        public bool GetIsBusyBool() => animator.GetBool(IsBusyHash);

        public void PlayTargetAnimation(string animationName) => animator.CrossFade(animationName, 0);

        public void PlayTargetAnimation(string animationName, bool isBusy)
        {
            animator.SetBool(IsBusyHash, isBusy);
            animator.CrossFade(animationName, 0);
        }

        /// <summary>Animation event; 1 enables rotation, 0 locks it.</summary>
        public void CanRotate(int canRotate) => this.canRotate = canRotate == 1;

        public bool GetCanRotate() => canRotate;

        public void OnAnimatorMove()
        {
            if (isBusy && agent != null) agent.nextPosition += animator.deltaPosition;
        }
    }
}
