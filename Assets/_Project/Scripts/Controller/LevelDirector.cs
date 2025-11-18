using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace TW
{
    public class LevelDirector : MonoBehaviour
    {
        [SerializeField]
        public List<GameVariables> gameVariables = new List<GameVariables>();

        public int currentGameEventIndex = -1;

        [SerializeField]
        public List<GameEvents> gameEvents = new List<GameEvents>();

        private void Start()
        {
            Debug.Log("OnEnable");
            MoveToNextEvent(0);
        }

        public void MoveToNextEvent(int index)
        {
            Debug.Log($"index {index}");
            if (gameEvents.Count > index && index > -1)
            {
                if(currentGameEventIndex > -1)
                {
                    foreach (var callers in gameEvents[currentGameEventIndex].stepsCallers)
                    {
                        callers.onCallNextStep -= MoveToNextEvent;
                    }
                }
                currentGameEventIndex = index;
                foreach (var callers in gameEvents[currentGameEventIndex].stepsCallers)
                {
                    callers.onCallNextStep += MoveToNextEvent;
                }

                gameEvents[currentGameEventIndex].action?.Invoke();
            }

        }

        public void SpawnDialogue(DialogueList dialogue)
        {
            Debug.Log($"SpawnDialogue");
            if (NetworkGameManager.Singleton == null || !NetworkGameManager.Singleton.IsServer) return;
            Debug.Log($"SpawnDialogue and is server");

            Debug.Log(DialogueMenu.instance);
            Debug.Log(NetworkGameManager.Singleton);
            if (DialogueMenu.instance == null)
                (NetworkGameManager.Singleton as NetworkGameManager).SpawnDialogueCanvas(dialogue);
            else
                DialogueMenu.instance.SetDialogueList(dialogue);
        }
    }

    [Serializable]
    public struct GameVariables
    {
        public string eventName;
        public bool hasHappened;
    }

    [Serializable]
    public struct GameEvents
    {
        public UnityEvent action;
        public List<CallLevelDirectorStep> stepsCallers;
    }
}
