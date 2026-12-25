namespace Stickies.Core.Overlay
{
    /// <summary>
    /// Tells whether a Revit tool (placing a wall, moving an element, ...) is probably running, so that clicks on markers
    /// can go to the tool. Revit has no direct answer, but it raises Idling whenever the mouse rests, except while a tool
    /// or an edit mode is active. So a mouse that rested without an Idling means a tool is running; the next Idling
    /// means it has ended. Without such evidence the answer is "no tool", and markers take their clicks as usual.
    /// Times are Environment.TickCount values.
    /// </summary>
    public sealed class ToolGuess
    {
        /// <summary>How long the mouse must have rested for an Idling to be expected (milliseconds).</summary>
        public const int Rest = 300;

        private bool _hasMoved, _toolSeen;
        private int _lastMove;

        /// <summary>Revit is idle: no tool is running.</summary>
        public void Idle()
        {
            _hasMoved = false;
            _toolSeen = false;
        }

        public void MouseMoved(int tick)
        {
            if (RestedWithoutIdle(tick)) _toolSeen = true;
            _hasMoved = true;
            _lastMove = tick;
        }

        public bool IsToolRunning(int tick) => _toolSeen || RestedWithoutIdle(tick);

        private bool RestedWithoutIdle(int tick) => _hasMoved && unchecked(tick - _lastMove) >= Rest;
    }
}
