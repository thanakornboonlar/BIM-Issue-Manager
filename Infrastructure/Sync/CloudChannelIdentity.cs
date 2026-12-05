using System;

namespace BIMIssueManager.AddIn.Infrastructure.Sync
{
    /// <summary>
    /// Shared Cloud Sync channel identity rule (single source of truth for Desktop).
    /// MUST stay identical to <c>cloudChannelIdForBuilding</c> in
    /// <c>web-portal/src/lib/bimsync-exporter.ts</c>:
    /// the channel is the building UUID itself when it is a canonical, non-empty
    /// <c>xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx</c> GUID (case-insensitive, emitted lowercase);
    /// any other building id (local dev ids) yields no channel and the package omits &lt;ChannelId&gt;.
    /// </summary>
    internal static class CloudChannelIdentity
    {
        internal static Guid? FromBuildingId(string buildingId)
        {
            var trimmed = (buildingId ?? string.Empty).Trim();
            return Guid.TryParseExact(trimmed, "D", out var parsed) && parsed != Guid.Empty
                ? parsed
                : (Guid?)null;
        }

        /// <summary>
        /// Peer rule for packages pulled from one building's Cloud Sync feed: a package whose
        /// &lt;ChannelId&gt; matches the building channel is a peer, and so is a legacy package
        /// with no &lt;ChannelId&gt; (pushed before channel ids existed, or from a non-GUID building),
        /// because the server already scopes the feed to this building. A package stamped with a
        /// different channel is never a peer.
        /// </summary>
        internal static bool IsSameCloudChannel(Guid? manifestChannelId, Guid? expectedCloudChannelId)
        {
            if (!manifestChannelId.HasValue || manifestChannelId.Value == Guid.Empty)
            {
                return true;
            }

            return expectedCloudChannelId.HasValue && manifestChannelId.Value == expectedCloudChannelId.Value;
        }
    }
}
