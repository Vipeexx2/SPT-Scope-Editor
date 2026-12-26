#if SPT4
// What SPT 4 (Unity 2022, Mono) does differently, so that the rest of the code is the same for both games.
using System;
using UnityEngine;

namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}

namespace ScopeEditor
{
    internal static class Spt4
    {
        /// <summary>SPT 5 needs its own cast between game types. Here a normal one does.</summary>
        public static T TryCast<T>(this object value) where T : class => value as T;

        extension(UnityEngine.Object value)
        {
            /// <summary>Something that identifies the object, also after it is destroyed.</summary>
            public IntPtr Pointer => (IntPtr)value.GetInstanceID();
        }
    }
}
#endif
