using Unity.Netcode.Components;
using UnityEngine;

namespace TW
{
    [DisallowMultipleComponent]
    public class ClientNetworkTransform : NetworkTransform
    {
        // NGO 2.x NetworkTransform has its own inherited "AuthorityMode" field, which hides our enum
        // inside this class, so the type is written out in full.
        [SerializeField]
        public global::TW.AuthorityMode mode = global::TW.AuthorityMode.Client;

        protected override bool OnIsServerAuthoritative() => mode == global::TW.AuthorityMode.Server;

        public void SetServerAuthorative(global::TW.AuthorityMode authorityMode) => mode = authorityMode;
    }
}
