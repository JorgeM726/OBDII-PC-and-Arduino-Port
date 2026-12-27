using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.App;
using AndroidX.Core.View;
using AndroidX.ViewPager2.Widget;
using Google.Android.Material.Tabs;
using Microsoft.Maui.Controls.Handlers.Compatibility;
using Microsoft.Maui.Controls.Platform.Compatibility;
using Microsoft.Maui.Platform;
using ObdReader.Mobile.Views;
using AView = Android.Views.View;
using Insets = AndroidX.Core.Graphics.Insets;

namespace ObdReader.Mobile.Navigation;

/// <summary>
/// El menú va abajo y las secciones se pasan deslizando. En MAUI hay que elegir: la barra inferior no se desliza y las
/// pestañas que se deslizan van arriba. Aquí se usan las segundas (un ViewPager2), con sus pestañas ocultas y nuestra barra
/// (<see cref="BottomBarView"/>) debajo.
/// </summary>
public sealed class BottomTabsShellRenderer : ShellRenderer
{
    protected override IShellSectionRenderer CreateShellSectionRenderer(ShellSection shellSection) => new SectionRenderer(this);

    private sealed class SectionRenderer(IShellContext context) : ShellSectionRenderer(context)
    {
        private BottomBarView? _bar;

        public override AView? OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            var pages = base.OnCreateView(inflater, container, savedInstanceState);
            if (pages is not ViewGroup group || Find<TabLayout>(group) is not { Parent: ViewGroup header } || ShellContext.Shell.Handler?.MauiContext is not { } maui)
            {
                return pages;
            }
            // Siguen conectadas al ViewPager2, pero no ocupan lugar.
            header.Visibility = ViewStates.Gone;

            // Al tocar, sin deslizar: con la app recién abierta, el deslizamiento a una página que apenas se está creando a veces se pasaba a la siguiente.
            var pager = Find<ViewPager2>(group);
            _bar = new BottomBarView(ShellSection, content =>
            {
                pager?.SetCurrentItem(ShellSection.Items.IndexOf(content), smoothScroll: false);
                ShellSection.CurrentItem = content;
            }) { Parent = ShellContext.Shell };
            var bar = _bar.ToPlatform(maui);
            var frame = new LinearLayout(Context) { Orientation = Orientation.Vertical };
            frame.AddView(pages, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
            frame.AddView(bar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            ViewCompat.SetOnApplyWindowInsetsListener(frame, new InsetsListener(_bar, bar));
            return frame;
        }

        public override void OnDestroy()
        {
            _bar?.Detach();
            _bar = null;
            base.OnDestroy();
        }

        private static T? Find<T>(ViewGroup parent) where T : AView
        {
            for (int i = 0; i < parent.ChildCount; i++)
            {
                var child = parent.GetChildAt(i);
                var found = child as T ?? (child is ViewGroup group ? Find<T>(group) : null);
                if (found is not null)
                {
                    return found;
                }
            }
            return null;
        }
    }

    /// <summary>
    /// La barra llega hasta el borde de la pantalla, por detrás de la zona de gestos del sistema. Con el teclado abierto se
    /// esconde, para dejarle el lugar a lo que se escribe.
    /// </summary>
    private sealed class InsetsListener(BottomBarView bar, AView platformBar) : Java.Lang.Object, IOnApplyWindowInsetsListener
    {
        public WindowInsetsCompat? OnApplyWindowInsets(AView? view, WindowInsetsCompat? insets)
        {
            if (view?.Context is not { } context || insets is null)
            {
                return insets;
            }
            bool typing = insets.IsVisible(WindowInsetsCompat.Type.Ime());
            platformBar.Visibility = typing ? ViewStates.Gone : ViewStates.Visible;
            var system = insets.GetInsets(WindowInsetsCompat.Type.SystemBars()) ?? Insets.None!;
            bar.BottomInset = context.FromPixels(system.Bottom);
            if (typing)
            {
                return insets;
            }
            // Las páginas terminan donde empieza la barra: ya no tienen que apartarse del borde de abajo.
            return new WindowInsetsCompat.Builder(insets)
                .SetInsets(WindowInsetsCompat.Type.SystemBars(), Insets.Of(system.Left, system.Top, system.Right, 0))!
                .Build();
        }
    }
}
