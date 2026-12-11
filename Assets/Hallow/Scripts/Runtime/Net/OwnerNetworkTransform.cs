using Unity.Netcode.Components;
using UnityEngine;

namespace Hallow.Net
{
    /// <summary>NetworkTransform driven by the owning client (players move without lag).</summary>
    [DisallowMultipleComponent]
    public class OwnerNetworkTransform : NetworkTransform
    {
        protected override bool OnIsServerAuthoritative() => false;
    }
}
