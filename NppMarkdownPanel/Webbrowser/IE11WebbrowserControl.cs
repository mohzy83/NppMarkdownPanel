using PanelCommon;
using NppMarkdownPanel.Forms;
using SHDocVw;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using NppMarkdownPanel.Entities;

namespace NppMarkdownPanel.Webbrowser
{
    public class IE11WebbrowserControl : IWebbrowserControl
    {
        private System.Windows.Forms.WebBrowser webBrowserPreview;

        private int lastVerticalScroll = 0;
        public Action<string> StatusTextChangedAction { get; set; }
        public Action RenderingDoneAction { get; set; }
        public Action AfterInitCompletedAction { get; set; }
        public Action<int> CheckboxToggleAction { get; set; }
        public Action<int> RadioToggleAction { get; set; }

        private Action<string> openLocalFileInNppAction;

        bool webViewInitialized = false;

        public void Initialize(int zoomLevel, Action<string> openLocalFileInNppAction)
        {
            this.openLocalFileInNppAction = openLocalFileInNppAction;
            this.webBrowserPreview = new System.Windows.Forms.WebBrowser();
            this.webBrowserPreview.AllowWebBrowserDrop = false;
            this.webBrowserPreview.Dock = System.Windows.Forms.DockStyle.Fill;
            this.webBrowserPreview.Location = new System.Drawing.Point(0, 0);
            this.webBrowserPreview.Margin = new System.Windows.Forms.Padding(3, 4, 3, 4);
            this.webBrowserPreview.MinimumSize = new System.Drawing.Size(18, 21);
            this.webBrowserPreview.Name = "webBrowserPreview";
            this.webBrowserPreview.Size = new System.Drawing.Size(811, 573);
            this.webBrowserPreview.TabIndex = 0;
            this.webBrowserPreview.DocumentCompleted += new System.Windows.Forms.WebBrowserDocumentCompletedEventHandler(this.webBrowserPreview_DocumentCompleted);
            this.webBrowserPreview.Navigating += new System.Windows.Forms.WebBrowserNavigatingEventHandler(this.webBrowserPreview_Navigating);
            this.webBrowserPreview.StatusTextChanged += new System.EventHandler(this.webBrowserPreview_StatusTextChanged);
            webViewInitialized = true;
            if (AfterInitCompletedAction != null) AfterInitCompletedAction();
        }

        public void Dispose()
        {
            webBrowserPreview?.Dispose();
            webBrowserPreview = null;
            webViewInitialized = false;
        }

        public void AddToHost(Control host)
        {
            host.Controls.Add(this.webBrowserPreview);
        }

        private int CalculateAbsoluteYOffset(HtmlElement currentElement)
        {
            int baseY = currentElement.OffsetRectangle.Top;
            var offsetParent = currentElement.OffsetParent;
            while (offsetParent != null)
            {
                baseY += offsetParent.OffsetRectangle.Top;
                offsetParent = offsetParent.OffsetParent;
            }

            return baseY;
        }

        public void PrepareContentUpdate(bool preserveVerticalScrollPosition)
        {
            if (preserveVerticalScrollPosition)
            {
                SaveLastVerticalScrollPosition();
            }
            else
            {
                lastVerticalScroll = 0;
            }
        }

        public void ScrollToElementWithLineNo(int lineNo)
        {
            Application.DoEvents();
            if (webBrowserPreview.Document != null)
            {
                try
                {
                    var script = "var el = document.querySelector('[data-line=\"{0}\"]'); if (el) { el.getBoundingClientRect().top + window.pageYOffset - 20 } else {{ 0 }}";
                    var offset = webBrowserPreview.Document.InvokeScript("eval", new object[] { string.Format(script, lineNo) });
                    if (offset is int || offset is double)
                    {
                        webBrowserPreview.Document.Window.ScrollTo(0, Convert.ToInt32(offset));
                    }
                }
                catch
                {
                    // fallback to getElementById for backward compatibility
                    HtmlElement child = null;
                    for (int i = lineNo; i >= 0; i--)
                    {
                        var htmlElement = webBrowserPreview.Document.GetElementById(i.ToString());
                        if (htmlElement != null)
                        {
                            child = htmlElement;
                            break;
                        }
                    }
                    if (child != null)
                        webBrowserPreview.Document.Window.ScrollTo(0, CalculateAbsoluteYOffset(child) - 20);
                }
            }
        }

        public void SetContent(string content, string body, string style, string currentDocumentPath)
        {
            webBrowserPreview.DocumentText = content;
        }

        /// <summary>
        /// Increase Zoomlevel in case of higher DPI settings
        /// </summary>
        public void SetZoomLevel(int zoomLevelVal)
        {
            Application.DoEvents();

            var browserInst = ((SHDocVw.IWebBrowser2)(webBrowserPreview.ActiveXInstance));

            int zoomLevel = zoomLevelVal;

            browserInst.ExecWB(OLECMDID.OLECMDID_OPTICAL_ZOOM, OLECMDEXECOPT.OLECMDEXECOPT_DONTPROMPTUSER, zoomLevel, IntPtr.Zero);
        }

        /// <summary>
        /// Saves the last vertical scrollpositions, after reloading the position will be 0
        /// </summary>
        private void SaveLastVerticalScrollPosition()
        {
            if (webBrowserPreview.Document != null)
            {
                try
                {
                    lastVerticalScroll = webBrowserPreview.Document.GetElementsByTagName("HTML")[0].ScrollTop;
                }
                catch { }
            }
        }

        private void GoToLastVerticalScrollPosition()
        {
            webBrowserPreview.Document.Window.ScrollTo(0, lastVerticalScroll);
            Application.DoEvents();
        }


        private void webBrowserPreview_DocumentCompleted(object sender, WebBrowserDocumentCompletedEventArgs e)
        {
            Cursor.Current = Cursors.IBeam;
            GoToLastVerticalScrollPosition();
            if (RenderingDoneAction != null) RenderingDoneAction();

        }

        private void webBrowserPreview_Navigating(object sender, WebBrowserNavigatingEventArgs e)
        {
            var url = e.Url.ToString();

            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                // External link: never navigate the preview in-panel (no
                // address bar, no back button) — cancel and hand it to the
                // system browser.
                e.Cancel = true;
                try
                {
                    using (Process.Start(
                        new ProcessStartInfo(url) { UseShellExecute = true })) { }
                }
                catch (Exception)
                {
                }
                return;
            }

            if (url.StartsWith("about:blank"))
            {
                // Jump to correct anchor on the page
                if (url.Contains("#"))
                {
                    var urlParts = url.Split('#');
                    e.Cancel = true;
                    var element = webBrowserPreview.Document.GetElementById(urlParts[1]);
                    if (element != null)
                    {
                        element.Focus();
                        element.ScrollIntoView(true);
                    }
                }
                return;
            }

            // Everything else (file://, unknown and OS protocol handlers) is
            // cancelled without execution — same default-deny policy as the
            // WebView2 control.
            e.Cancel = true;
        }

        private void webBrowserPreview_StatusTextChanged(object sender, EventArgs e)
        {
            if (StatusTextChangedAction != null)
                StatusTextChangedAction(webBrowserPreview.StatusText);
        }

        public Bitmap MakeScreenshot()
        {
            var screenshot = new Bitmap(webBrowserPreview.Width, webBrowserPreview.Height);
            ActiveXScreenShotMaker.GetImage(webBrowserPreview.ActiveXInstance, screenshot, Color.White);
            return screenshot;
        }

        public string GetRenderingEngineName()
        {
            return Settings.RENDERING_ENGINE_WEBVIEW1_IE11;
        }

        public bool IsInitialized()
        {
            return webViewInitialized && webBrowserPreview != null;
        }

        public void CurrentDocumentRenamed(string newDocumentPath)
        {

        }

        public void StopScrollPositionTracking()
        {

        }

        public void ExportToPdf(string filePath)
        {
            if (!IsInitialized()) return;
            try
            {
                var browser = (SHDocVw.IWebBrowser2)webBrowserPreview.ActiveXInstance;
                browser.ExecWB(OLECMDID.OLECMDID_PRINT, OLECMDEXECOPT.OLECMDEXECOPT_PROMPTUSER, IntPtr.Zero, IntPtr.Zero);
            }
            catch { }
        }
    }
}
