using System;
using UnityEngine;

namespace TW
{
    public class CallLevelDirectorStep : MonoBehaviour
    {
        public Action<int> onCallNextStep;

        public int index = -1;

        public void CallStep()
        {
            Debug.Log(index);
            if(index < 0)
            {
                Debug.LogWarning("Next Step Index not defined");
                return;
            }
            onCallNextStep?.Invoke(index);
        }
    }
}