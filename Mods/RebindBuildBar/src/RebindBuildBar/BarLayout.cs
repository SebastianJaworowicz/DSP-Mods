namespace RebindBuildBar
{
    internal static class BarLayout
    {
        internal const int LastCategory = 8;
        internal const int LastSlot = 10;

        internal static bool IsEditableCategory(int category) => category >= 1 && category <= LastCategory;

        internal static bool IsEditable<T>(T[,] layout, int category, int slot) => layout != null && IsEditableCategory(category) && category < layout.GetLength(0) && slot >= 1 && slot <= LastSlot && slot < layout.GetLength(1);

        internal static bool TrySwap<T>(T[,] layout, int category, int source, int target) where T : class
        {
            if (source == target || !IsEditable(layout, category, source) || !IsEditable(layout, category, target) || layout[category, source] == null) return false;
            var item = layout[category, target];
            layout[category, target] = layout[category, source];
            layout[category, source] = item;
            return true;
        }

        internal static void RestoreCategory<T>(T[,] target, T[,] defaults, int category)
        {
            for (int slot = 1; slot <= LastSlot; slot++)
                if (IsEditable(target, category, slot) && IsEditable(defaults, category, slot)) target[category, slot] = defaults[category, slot];
        }
    }

    internal sealed class SlotGesture
    {
        private const float MoveThresholdSquared = 64f;
        internal bool Active { get; private set; }
        internal bool Moved { get; private set; }
        internal bool Cancelled { get; private set; }
        internal int Category { get; private set; }
        internal int Slot { get; private set; }
        private float startX, startY;

        internal void Begin(int category, int slot, float x, float y)
        {
            Reset();
            if (!BarLayout.IsEditableCategory(category) || slot < 1 || slot > BarLayout.LastSlot) return;
            Active = true;
            Category = category;
            Slot = slot;
            startX = x;
            startY = y;
        }

        internal void Observe(int category, float x, float y, bool valid)
        {
            if (!Active) return;
            if (category != Category || !valid) Cancelled = true;
            float dx = x - startX, dy = y - startY;
            if (dx * dx + dy * dy > MoveThresholdSquared) Moved = true;
        }

        internal bool IsClick(int category, int slot) => Active && !Cancelled && !Moved && Category == category && Slot == slot;

        internal bool CanDrop(int category, int slot) => Active && !Cancelled && Moved && Category == category && slot >= 1 && slot <= BarLayout.LastSlot && slot != Slot;

        internal void Reset()
        {
            Active = Moved = Cancelled = false;
            Category = Slot = -1;
        }
    }
}
