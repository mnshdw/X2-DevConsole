using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DevConsole.Runtime.UI
{
    // Invisible uGUI rectangle placed under an IMGUI window.
    //
    // IMGUI does not stop mouse input from reaching the game. The game's picking systems
    // (Picking2D/3D, GeoscapePickingSystem) skip the world when EventSystem reports the pointer
    // over a uGUI object, so an invisible raycast target on a top-most overlay canvas makes
    // clicks on our windows stop there instead of selecting things on the globe or on the
    // game's own UI underneath.
    public sealed class UiBlocker
    {
        private static readonly List<UiBlocker> Active = new();

        private readonly string _name;
        private GameObject? _root;
        private RectTransform? _area;
        private Rect _screenRect;
        private bool _shown;

        public UiBlocker(string name)
        {
            _name = name;
        }

        // screenRect uses IMGUI screen coordinates (origin top-left, pixels).
        public void Show(Rect screenRect)
        {
            if (!EnsureCreated())
                return;
            _screenRect = screenRect;
            _area!.anchoredPosition = new Vector2(screenRect.x, Screen.height - screenRect.yMax);
            _area.sizeDelta = new Vector2(screenRect.width, screenRect.height);
            if (!_shown)
            {
                _root!.SetActive(true);
                _shown = true;
                Active.Add(this);
            }
        }

        public void Hide()
        {
            if (!_shown)
                return;
            _shown = false;
            Active.Remove(this);
            if (_root != null)
                _root.SetActive(false);
        }

        public void Destroy()
        {
            Hide();
            if (_root != null)
                Object.Destroy(_root);
            _root = null;
            _area = null;
        }

        // True when the mouse is over any shown blocker. Input.mousePosition is bottom-left.
        public static bool IsPointerOverAny()
        {
            if (Active.Count == 0)
                return false;
            var mouse = Input.mousePosition;
            var imgui = new Vector2(mouse.x, Screen.height - mouse.y);
            foreach (var blocker in Active)
            {
                if (blocker._screenRect.Contains(imgui))
                    return true;
            }
            return false;
        }

        private bool EnsureCreated()
        {
            if (_root != null)
                return true;
            try
            {
                _root = new GameObject(_name);
                Object.DontDestroyOnLoad(_root);
                var canvas = _root.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = short.MaxValue;
                _root.AddComponent<GraphicRaycaster>();

                var area = new GameObject("Area", typeof(RectTransform));
                area.transform.SetParent(_root.transform, false);
                var image = area.AddComponent<Image>();
                image.color = new Color(0f, 0f, 0f, 0f);
                image.raycastTarget = true;

                _area = area.GetComponent<RectTransform>();
                _area.anchorMin = Vector2.zero;
                _area.anchorMax = Vector2.zero;
                _area.pivot = Vector2.zero;
                _root.SetActive(false);
                return true;
            }
            catch (System.Exception ex)
            {
                ModConstants.Log.Error($"{ModConstants.LogPrefix} UiBlocker '{_name}' setup failed: {ex}");
                _root = null;
                _area = null;
                return false;
            }
        }
    }
}
