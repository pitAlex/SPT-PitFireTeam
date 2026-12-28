using EFT.UI.Matchmaker;
using RouteSet = Il2CppSystem.Collections.Generic.HashSet<string>;

namespace pitTeam.Modules
{
    internal static class TeammateLocationAccess
    {
        internal static RouteSet ForGroup(MatchmakerPlayersController controller) =>
            Copy(controller?._eftSession?.Profile?.UnlockedLocations ?? controller?.CurrentPlayer?.Info?.UnlockedLocations);

        internal static RouteSet Copy(RouteSet source)
        {
            var routes = new RouteSet();
            if (source != null)
            {
                foreach (string route in source) routes.Add(route);
            }
            return routes;
        }
    }
}
