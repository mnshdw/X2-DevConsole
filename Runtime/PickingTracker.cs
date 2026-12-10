using System;
using Artitas;
using Artitas.Systems;
using Artitas.Utils;
using Common.Boards;
using Common.Input;
using Xenonauts.GroundCombat.Picking;
using static DevConsole.ModConstants;

namespace DevConsole.Runtime
{
    // Subscribes to MouseHoverReport and caches the latest GCPickingReport so the console
    // commands can read what's under the cursor without doing their own raycasts.
    // Registered on the GroundCombat world from DevConsoleLifecycle.OnWorldCreate.
    //
    // Runs inside the game's event loop on every mouse move: an exception here is fatal to the
    // game, so nothing may escape.
    public sealed class PickingTracker : EventSystem
    {
        public Entity? LastPickedEntity { get; private set; }
        public Address LastPickedAddress { get; private set; }

        // Tile under the cursor, even when the game picked nothing on it.
        public Address LastTileAddress { get; private set; }
        public bool HasPick { get; private set; }

        private bool _errorLogged;

        [Subscriber]
        public void OnHover(MouseHoverReport report)
        {
            try
            {
                var pick = report.GetFirstReport<GCPickingReport>();
                if (!pick.IsSet)
                    return;
                var p = pick.Value;
                LastPickedEntity = p.PickedEntity;
                LastPickedAddress = p.PickedAddress;
                // BoardTileAddress reads the board, which does not exist yet during the mission
                // briefing (the getter throws then).
                LastTileAddress = p.Board != null && p.BoardResult.success ? p.BoardTileAddress : Address.EMPTY;
                HasPick = true;
            }
            catch (Exception ex)
            {
                LastTileAddress = Address.EMPTY;
                if (!_errorLogged)
                {
                    _errorLogged = true;
                    Log.Error($"{LogPrefix} PickingTracker.OnHover failed (logged once): {ex}");
                }
            }
        }
    }
}
