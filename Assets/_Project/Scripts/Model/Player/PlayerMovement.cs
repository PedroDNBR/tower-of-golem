using System;
using Unity.Netcode;
using UnityEngine;

namespace TW
{
    [RequireComponent(typeof(Rigidbody))]
    public class PlayerMovement : NetworkBehaviour
    {
        [SerializeField] NetworkVariable<float> speed = new NetworkVariable<float>(5f);
        [SerializeField] NetworkVariable<float> jump = new NetworkVariable<float>(5f);
        [SerializeField] NetworkVariable<float> dash = new NetworkVariable<float>(5f);
        [SerializeField] NetworkVariable<float> dashTime = new NetworkVariable<float>(1.3f);
        [SerializeField] NetworkVariable<float> dashCost = new NetworkVariable<float>(0.5f);
        [SerializeField] NetworkVariable<float> dashRegen = new NetworkVariable<float>(0.5f);
        [SerializeField] private Transform groundChecker;
        [SerializeField] private float groundDetectionRayStartPoint;
        [SerializeField] private float minimumDistanceNeededToBeginFall;

        [SerializeField] LayerMask groundLayer;

        public Vector3 movementInput;

        private Rigidbody rigid;

        private float dashTimerCount = 0;

        private bool isGrounded = false;

        // current / max
        public event Action<float, float> StaminaChanged;

        public bool isRoundScenario = true;

        public void Init()
        {
            rigid = GetComponentInChildren<Rigidbody>();
        }

        private void Update()
        {
            if (!IsLocalPlayer) return;
            CalculateIsGrounded();
            CalculateDashTimer();
        }

        public void Movement(float horizontal, float vertical, float delta)
        {
            if (horizontal == 0 && vertical == 0) return;
            if (!isGrounded) return;

            if (isRoundScenario)
                AroundMovement(horizontal, vertical, delta);
            else
                NormalMovement(horizontal, vertical, delta);
        }

        private void NormalMovement(float horizontal, float vertical, float delta)
        {
            Vector3 velocity = new Vector3(vertical, 0, -horizontal);
            rigid.AddTorque(velocity * speed.Value * delta * 10);
        }

        private void AroundMovement(float horizontal, float vertical, float delta)
        {
            Vector3 centerPosition = new Vector3(0, 0, 0);
            Vector3 radial = rigid.position - centerPosition;
            radial.y = 0f;

            Vector3 radialDir = radial.normalized;
            Vector3 tangentDir = Vector3.Cross(Vector3.up, radialDir);

            Vector3 moveDir = (tangentDir * -horizontal + radialDir * -vertical);
            moveDir.Normalize();

            Vector3 torqueAxis = Vector3.Cross(Vector3.up, moveDir);
            rigid.AddTorque(torqueAxis * delta * 1000);
        }

        public void Jump()
        {
            if (dashTimerCount < dashCost.Value) return;
            if (!isGrounded) return;

            rigid.AddForce(Vector3.up * jump.Value, ForceMode.Impulse);
            ConsumeStamina();
        }

        private void ConsumeStamina()
        {
            dashTimerCount -= dashCost.Value;
            InvokeStaminaChanged();
        }

        public void Dash(float horizontal, float vertical)
        {
            if (dashTimerCount < dashCost.Value) return;

            if (isRoundScenario)
                AroundDash(horizontal, vertical);
            else
                NormalDash(horizontal, vertical);

            
            ConsumeStamina();
        }

        private void AroundDash(float horizontal, float vertical)
        {
            Vector3 centerPosition = new Vector3(0, 0, 0);
            Vector3 radial = rigid.position - centerPosition;
            radial.y = 0f;

            Vector3 radialDir = radial.normalized;
            Vector3 tangentDir = Vector3.Cross(Vector3.up, radialDir);

            Vector3 moveDir = (tangentDir * vertical + radialDir * -horizontal);
            moveDir.Normalize();

            Vector3 torqueAxis = Vector3.Cross(Vector3.up, moveDir);
            //Vector3 dashVelocity = new Vector3(horizontal, 0, vertical);
            rigid.AddForce(torqueAxis * dash.Value, ForceMode.Impulse);
        }

        private void NormalDash(float horizontal, float vertical)
        {
            Vector3 dashVelocity = new Vector3(horizontal, 0, vertical);
            rigid.AddForce(dashVelocity * dash.Value, ForceMode.Impulse);
        }

        private void CalculateIsGrounded()
        {
            RaycastHit hit;
            Vector3 origin = transform.position;
            origin.y += groundDetectionRayStartPoint;

            if (Physics.Raycast(origin, -Vector3.up, out hit, minimumDistanceNeededToBeginFall, groundLayer))
                isGrounded = true;
            else
                isGrounded = false;

            Debug.DrawRay(origin, -Vector3.up * minimumDistanceNeededToBeginFall, Color.red);
        }

        private void CalculateDashTimer()
        {
            if (dashTimerCount < dashTime.Value)
            {
                dashTimerCount += Time.deltaTime * dashRegen.Value;
                InvokeStaminaChanged();
            }
        }

        protected void InvokeStaminaChanged() => StaminaChanged?.Invoke(dashTimerCount, dashTime.Value);

        public Rigidbody GetRigidbody() => rigid;
    }
}

