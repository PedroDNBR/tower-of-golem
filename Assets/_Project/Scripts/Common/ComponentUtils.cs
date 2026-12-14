using UnityEngine;

namespace TW
{
    public static class ComponentUtils
    {
        /// <summary>
        /// Looks for <typeparamref name="T"/> on the object, then its children, then its parents.
        /// Uses Unity's null comparison, so destroyed components are treated as missing.
        /// </summary>
        public static T FindInHierarchy<T>(GameObject target) where T : Component
        {
            if (target == null) return null;

            T found = target.GetComponent<T>();
            if (found != null) return found;

            found = target.GetComponentInChildren<T>();
            if (found != null) return found;

            return target.GetComponentInParent<T>();
        }

        public static T FindInHierarchy<T>(Component target) where T : Component =>
            target == null ? null : FindInHierarchy<T>(target.gameObject);
    }
}
