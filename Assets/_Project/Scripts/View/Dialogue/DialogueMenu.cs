using System;
using TMPro;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TW
{
    public class DialogueMenu : NetworkBehaviour
    {
        public static DialogueMenu instance;

        public Action OnDialogStarted;
        public Action OnDialogEnded;

        [Header("UI")]
        public TMP_Text title;
        public TMP_Text dialogue;
        public Button NextButton;

        [Header("System")]
        [SerializeField]
        private DialogueList dialogueList;
    
        public NetworkVariable<int> currentIndex = new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public NetworkVariable<bool> isEnabled = new NetworkVariable<bool>(true);

        private void OnEnable() => OnDialogStarted?.Invoke();

        private void OnDisable() => OnDialogEnded?.Invoke();

        public void Awake()
        {
            instance = this;
           
            isEnabled.OnValueChanged += (bool previousValue, bool newValue) =>
            {
                gameObject.SetActive(newValue);
            };
            gameObject.SetActive(isEnabled.Value);

        }

        private void Start()
        {
            NextButton.gameObject.SetActive(NetworkManager.Singleton.IsHost);
            currentIndex.OnValueChanged += (int previousValue, int newValue) =>
            {
                NextDialogue(newValue);
            };
            if (NetworkManager.Singleton.IsServer) currentIndex.Value = 0;
            NextButton.onClick.AddListener(() => { currentIndex.Value++; });
            EventSystem.current.SetSelectedGameObject(NextButton.gameObject);
        }

        protected void NextDialogue(int index)
        {
            if (index >= dialogueList.dialogues.Count)
            {
                gameObject.SetActive(false);
                return;
            }
            SetUI(dialogueList.dialogues[index]);
        }

        protected void SetUI(DialogueData data)
        {
            title.text = data.character.characterName;
            dialogue.text = DialogueDatabase.Dialogues[data.dialogueIndex];
        }

        public void SetDialogueList(DialogueList dialogueList)
        {
            this.dialogueList = dialogueList;

            if(IsServer)
                currentIndex.Value = 0;

            gameObject.SetActive(true);
        }
    }    
}
