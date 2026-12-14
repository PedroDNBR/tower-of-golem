using System;
using System.Collections.Generic;

namespace TW
{
    /// <summary>
    /// Owns one instance of each state per AI. States keep per-enemy data in fields,
    /// so sharing a single instance between enemies corrupts them.
    /// </summary>
    public sealed class AIStateSet
    {
        private static readonly Dictionary<string, Type> statesByName = new()
        {
            { "roamingState", typeof(RoamingState) },
            { "enemyRoamingState", typeof(EnemyRoamingState) },
            { "attackPlayerState", typeof(AttackPlayerState) },
            { "followPlayerState", typeof(FollowPlayerState) },
            { "circleAroundPlayerState", typeof(CircleAroundPlayerState) },
            { "runAwayFromPlayerState", typeof(RunAwayFromPlayerState) },
            { "unarmedState", typeof(UnarmedState) },
            { "dogChasePlayerState", typeof(DogChasePlayerState) },
            { "knightFollowPlayerState", typeof(KnightFollowPlayerState) },
            { "knightAttackPlayerState", typeof(KnightAttackPlayerState) },
            { "knightAvoidingHitState", typeof(KnightAvoidingHitState) },
            { "knightBackingOffState", typeof(KnightBackingOffState) },
        };

        private readonly Dictionary<Type, IAIState> states = new();

        public T Get<T>() where T : IAIState, new()
        {
            if (!states.TryGetValue(typeof(T), out IAIState state))
            {
                state = new T();
                states[typeof(T)] = state;
            }
            return (T)state;
        }

        public IAIState Get(Type type)
        {
            if (!states.TryGetValue(type, out IAIState state))
            {
                state = (IAIState)Activator.CreateInstance(type);
                states[type] = state;
            }
            return state;
        }

        /// <summary>Resolves the names used by animation events.</summary>
        public IAIState GetByName(string name) =>
            statesByName.TryGetValue(name, out Type type) ? Get(type) : null;
    }
}
