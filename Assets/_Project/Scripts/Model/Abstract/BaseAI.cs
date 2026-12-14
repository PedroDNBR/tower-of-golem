using UnityEngine;
using UnityEngine.AI;
using System;
using Unity.Netcode;
using System.Collections.Generic;
using Random = UnityEngine.Random;

namespace TW
{
    public abstract class BaseAI : NetworkBehaviour
    {
        private const float ThreatDecayRate = .2f;
        private const float RecentDamageWindow = 5f;
        private const float TotalDamageWeight = 1.5f;
        private const float RecentDamageWeight = 2f;
        private const float ProximityScoreRange = 15f;
        private const float TargetScoreJitter = 2f;

        public string aiName = "AI test";

        public float maxAttackDistance = 20;
        public float minAttackDistance = 2;
        public float stoppingDistance = 1f;
        public float walkSpeed = 5f;
        public float walkRadius = 10f;
        public float rotationSpeed = 10f;

        public float maxSightRangeRadius = 10f;

        public LayerMask detectionLayer;

        public ActionSnapshot[] actionSnapshots;

        public Vector3 circlePos = Vector3.zero;
        public Vector3 finalDestination;

        public PlayerController currentPlayerInsight;
        public ActionSnapshot currentSnapshot;

        public EnemyController enemyController;

        public NavMeshAgent agent;

        public bool actionFlag = false;
        public float recoveryTimer;

        public string currentStateName;

        public Action<PlayerController> playerFound;

        public IAIState followPlayerState;

        protected IAIState currentState;

        protected readonly Dictionary<PlayerController, ThreatData> threatTable = new();

        public IAIState CurrentState { get => currentState; }
        public string EnemyName { get => aiName; }
        public NavMeshAgent Agent { get => agent; }
        public EnemyController EnemyController { set => enemyController = value; }

        /// <summary>Per-instance states; see <see cref="AIStateSet"/>.</summary>
        public AIStateSet StateSet { get; } = new AIStateSet();

        public virtual void SwitchState(IAIState newState)
        {
            if (newState == null) return;

            currentState?.Exit(this);
            currentState = newState;
            currentState.Enter(this);
            currentStateName = newState.ToString();
        }

        public virtual void Init()
        {
            agent = GetComponent<NavMeshAgent>();
            agent.speed = 0;
            SetFollowPlayerState();
            SwitchState(StateSet.Get<RoamingState>());
        }

        protected virtual void SetFollowPlayerState() => followPlayerState = StateSet.Get<FollowPlayerState>();

        private void Update()
        {
            if (!IsServer || !enabled) return;

            UpdateAnimation();
            SetSpeedBasedOnIfIsBusy();
            currentState?.Execute(this);
            DecayThreat();
        }

        private void DecayThreat()
        {
            foreach (var kvp in threatTable)
                kvp.Value.recentDamage = Mathf.Max(0, kvp.Value.recentDamage - Time.deltaTime * ThreatDecayRate);
        }

        /// <summary>Scales the forward blend; subclasses speed it up while sprinting.</summary>
        protected virtual float ForwardAnimationMultiplier => 1f;

        public virtual void UpdateAnimation()
        {
            Vector3 velocity = agent.velocity;
            velocity.y = 0;

            Vector3 moveDir = velocity.normalized;
            float speedRatio = Mathf.Clamp01(velocity.magnitude / walkSpeed);

            float forwardAmount = Vector3.Dot(moveDir, transform.forward) * speedRatio;
            float strafeAmount = Vector3.Dot(moveDir, transform.right) * speedRatio;

            enemyController.AnimatorController.SetMovementValue(strafeAmount, forwardAmount * ForwardAnimationMultiplier);

            Vector3 target = currentPlayerInsight != null ? currentPlayerInsight.transform.position : agent.destination;
            Vector3 direction = transform.position - target;
            float angle = Vector3.SignedAngle(-transform.forward, direction, transform.up);

            enemyController.AnimatorController.SetRotationValue(angle / 180f);
        }

        public virtual void TrackPlayer()
        {
            RaycastHit[] hits = Physics.SphereCastAll(
                transform.position, maxSightRangeRadius, Vector3.forward, maxSightRangeRadius, detectionLayer);

            for (int i = 0; i < hits.Length; i++)
            {
                PlayerController player = hits[i].transform.GetComponent<PlayerController>();
                if (player == null) continue;

                currentPlayerInsight = player;
                playerFound?.Invoke(currentPlayerInsight);
            }
        }

        public virtual Vector3 FindRoamingSpot()
        {
            NavMeshPath path = new NavMeshPath();
            const int attempts = 3;

            for (int i = 0; i < attempts; i++)
            {
                Vector3 randomDirection = Random.insideUnitSphere * walkRadius + transform.position;

                if (!NavMesh.SamplePosition(randomDirection, out NavMeshHit hit, walkRadius, NavMesh.AllAreas))
                    continue;

                if (agent.CalculatePath(hit.position, path) && path.status == NavMeshPathStatus.PathComplete)
                    return hit.position;
            }

            return transform.position;
        }

        public Vector3 GetLocationAroundPosition(float min = 1.1f, float max = 1.6f)
        {
            Quaternion rotation = Quaternion.Euler(0, Random.Range(-170f, 170f), 0);
            return rotation * Vector3.forward * Random.Range(min, max);
        }

        public ActionSnapshot GetAction(float distance, float angle)
        {
            int totalScore = 0;
            for (int i = 0; i < actionSnapshots.Length; i++)
            {
                if (IsActionInRange(actionSnapshots[i], distance, angle))
                    totalScore += actionSnapshots[i].score;
            }

            int roll = Random.Range(0, totalScore + 1);
            int accumulated = 0;

            for (int i = 0; i < actionSnapshots.Length; i++)
            {
                ActionSnapshot action = actionSnapshots[i];
                if (action.score == 0 || !IsActionInRange(action, distance, angle)) continue;

                accumulated += action.score;
                if (accumulated > roll) return action;
            }

            return null;
        }

        private static bool IsActionInRange(ActionSnapshot action, float distance, float angle) =>
            distance <= action.maxDist && distance >= action.minDist &&
            angle <= action.maxAngle && angle >= action.minAngle;

        public void HandleRotation(bool isAttacking = false)
        {
            if (!enemyController.AnimatorController.GetCanRotate()) return;

            Vector3 dir;
            if (isAttacking)
            {
                Vector3 objectivePosition = currentPlayerInsight != null
                    ? currentPlayerInsight.transform.position
                    : finalDestination;

                dir = objectivePosition - transform.position;
                dir.y = 0;
                dir.Normalize();

                if (dir == Vector3.zero) dir = transform.forward;
            }
            else
            {
                dir = agent.velocity;
                if (dir.sqrMagnitude <= 0.1f) return;
                dir.Normalize();
            }

            Quaternion targetRotation = Quaternion.LookRotation(dir);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, Time.deltaTime * rotationSpeed);
        }

        public void Die()
        {
            if (agent != null) agent.enabled = false;
            currentState = null;
        }

        public void SetSpeedBasedOnIfIsBusy()
        {
            float targetSpeed = enemyController.AnimatorController.GetIsBusyBool() ? 0 : walkSpeed;
            if (agent.speed != targetSpeed) agent.speed = targetSpeed;
        }

        public void RegisterDamage(PlayerController player, float damage)
        {
            if (!threatTable.TryGetValue(player, out ThreatData data))
            {
                data = new ThreatData();
                threatTable[player] = data;
            }

            data.totalDamage += damage;
            data.recentDamage += damage;
            data.lastDamageTime = Time.time;
        }

        public PlayerController GetBestTarget()
        {
            PlayerController bestTarget = null;
            float bestScore = float.MinValue;

            foreach (var kvp in threatTable)
            {
                PlayerController player = kvp.Key;
                ThreatData threat = kvp.Value;

                if (player == null || player.PlayerHealth.Health <= 0) continue;

                float score = threat.totalDamage * TotalDamageWeight;

                if (Time.time - threat.lastDamageTime <= RecentDamageWindow)
                    score += threat.recentDamage * RecentDamageWeight;

                float distance = Vector3.Distance(transform.position, player.transform.position);
                score += Mathf.Clamp(ProximityScoreRange - distance, 0f, ProximityScoreRange);
                score += Random.Range(0f, TargetScoreJitter);

                if (score <= bestScore) continue;

                bestScore = score;
                bestTarget = player;
            }

            return bestTarget;
        }
    }
}
