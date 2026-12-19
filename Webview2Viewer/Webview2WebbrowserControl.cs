using Microsoft.Web.WebView2.Core;
using PanelCommon;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Web;
using System.Windows.Forms;

namespace Webview2Viewer
{
    public class Webview2WebbrowserControl : IWebbrowserControl, IDisposable
    {
        const string virtualHostProtocol = "http://";
        const string virtualHostName = "markdownpanel-virtualhost";
        const string CONFIG_FOLDER_NAME = "MarkdownPanel";
        private Microsoft.Web.WebView2.WinForms.WebView2 webView;
        private bool webViewInitialized = false;

        public Action<string> StatusTextChangedAction { get; set; }
        public Action RenderingDoneAction { get; set; }
        public Action AfterInitCompletedAction { get; set; }
        public Action<int> CheckboxToggleAction { get; set; }
        public Action<int> RadioToggleAction { get; set; }

        private string currentBody;
        private string currentStyle;

        private string currentDocumentPath;

        private bool currentPageHasOutline;
        private bool forceFullReload;

        private Action<string> openLocalFileInNppAction;

        private CoreWebView2Environment environment = null;

        public Webview2WebbrowserControl()
        {
            webView = null;
        }

        public void Dispose()
        {
            webView?.Dispose();
            webView = null;
        }

        public void Initialize(int zoomLevel, Action<string> openLocalFileInNppAction)
        {
            this.openLocalFileInNppAction = openLocalFileInNppAction;
            var cacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), CONFIG_FOLDER_NAME, "webview2");
            //var props = new Microsoft.Web.WebView2.WinForms.CoreWebView2CreationProperties();
            //props.UserDataFolder = cacheDir;
            //props.AdditionalBrowserArguments = "--disable-web-security --allow-file-access-from-files --allow-file-access";
            webView = new Microsoft.Web.WebView2.WinForms.WebView2();
            webView.CoreWebView2InitializationCompleted += WebView_CoreWebView2InitializationCompleted;
            var opt = new CoreWebView2EnvironmentOptions();

            var scheduler = TaskScheduler.FromCurrentSynchronizationContext();
            CoreWebView2Environment.CreateAsync(null, cacheDir, opt)
                    .ContinueWith(envTask =>
                    {
                        if (envTask.IsFaulted)
                        {
                            return;
                        }

                        environment = envTask.Result;
                        webView.EnsureCoreWebView2Async(environment)
                            .ContinueWith(ensureTask =>
                            {
                                if (ensureTask.IsFaulted)
                                {
                                    return;
                                }

                                webView.AccessibleName = "webView";
                                webView.Name = "webView";
                                webView.ZoomFactor = ConvertToZoomFactor(zoomLevel);
                                webView.Source = new Uri("about:blank", UriKind.Absolute);
                                webView.Location = new Point(1, 27);
                                webView.Size = new Size(800, 424);
                                webView.Dock = DockStyle.Fill;
                                webView.TabIndex = 0;
                                webView.NavigationStarting += OnWebBrowser_NavigationStarting;
                                webView.CoreWebView2.WebMessageReceived += WebView_WebMessageReceived;
                                webView.NavigationCompleted += WebView_NavigationCompleted;
                                webView.ZoomFactor = ConvertToZoomFactor(zoomLevel);
                            }, scheduler);
                    }, scheduler);
        }

        private void WebView_CoreWebView2InitializationCompleted(object sender, CoreWebView2InitializationCompletedEventArgs e)
        {
            if (e.IsSuccess)
            {
                webViewInitialized = true;
                if (AfterInitCompletedAction != null) AfterInitCompletedAction();
            }
            else
            {
                MessageBox.Show("WebView2 Initialization Error: " + e?.InitializationException?.Message, "WebView2 Initialization Error");
            }

        }

        public void AddToHost(Control host)
        {
            host.Controls.Add(webView);
        }

        private void WebView_NavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (!IsInitialized()) return;

            if (!String.IsNullOrEmpty(currentDocumentPath) && scrollYForFilename.ContainsKey(currentDocumentPath) && scrollYForFilename[currentDocumentPath] > 0)
            {
                ExecuteWebviewScript(async () =>
                {
                    await webView.ExecuteScriptAsync("window.scrollBy(0, " + scrollYForFilename[currentDocumentPath] + " )");
                    RenderingDoneAction?.Invoke();
                });
            }

            if (e.IsSuccess)
            {
                ExecuteWebviewScript(async () =>
                {
                    // inject JS to listen to the "Scrollend" event
                    string jsScript = @"

                                window.addEventListener('scrollend', function() {
                                    window.chrome.webview.postMessage('scrollEndUpdate;' + window.scrollY);
                                });
                            ";
                    await webView.ExecuteScriptAsync(jsScript);
                });

                ExecuteWebviewScript(async () =>
                {
                    await webView.ExecuteScriptAsync(checkboxToggleScript);
                });

                ExecuteWebviewScript(async () =>
                {
                    await webView.ExecuteScriptAsync(radioToggleScript);
                });

                blockScrollUpdates = false;
            }

        }

        public Bitmap MakeScreenshot()
        {
            if (!IsInitialized()) return null;
            return null;
        }

        public void PrepareContentUpdate(bool preserveVerticalScrollPosition)
        {
            if (!IsInitialized()) return;
        }

        const string scrollScript =
            "var element = document.querySelector('[data-line=\"{0}\"]');\n" +
            "var headerOffset = 10;\n" +
            "var elementPosition = element.getBoundingClientRect().top;\n" +
            "var offsetPosition = elementPosition + window.pageYOffset - headerOffset;\n" +
            "window.scrollTo({{top: offsetPosition}});";

        const string checkboxToggleScript = @"
            var checkboxes = document.querySelectorAll('input[type=""checkbox""]');
            for (var i = 0; i < checkboxes.length; i++) {
                checkboxes[i].disabled = false;
            }
            if (!window.__checkboxToggleHandlerInstalled) {
                window.__checkboxToggleHandlerInstalled = true;
                document.addEventListener('click', function(e) {
                    if (e.target.tagName === 'INPUT' && e.target.type === 'checkbox') {
                        e.preventDefault();
                        var line = e.target.closest('[data-line]');
                        if (line) {
                            window.chrome.webview.postMessage('checkboxToggle;' + line.getAttribute('data-line'));
                        }
                    }
                }, true);
            }";

        const string radioToggleScript = @"
            var lis = document.querySelectorAll('li[data-line]');
            for (var i = 0; i < lis.length; i++) {
                var li = lis[i];
                var text = li.innerHTML;
                if (/^\([ xX]\)\s/.test(text)) {
                    li.innerHTML = text.replace(/^\([ xX]\)/, '<span class=""md-radio"">$&</span>');
                }
            }
            if (!window.__radioToggleHandlerInstalled) {
                window.__radioToggleHandlerInstalled = true;
                document.addEventListener('click', function(e) {
                    if (e.target.classList && e.target.classList.contains('md-radio')) {
                        e.preventDefault();
                        var line = e.target.closest('[data-line]');
                        if (line) {
                            var parentList = e.target.closest('ul, ol');
                            if (parentList) {
                                var radios = parentList.querySelectorAll('.md-radio');
                                for (var j = 0; j < radios.length; j++) {
                                    radios[j].textContent = '( )';
                                }
                            }
                            e.target.textContent = '(x)';
                            window.chrome.webview.postMessage('radioToggle;' + line.getAttribute('data-line'));
                        }
                    }
                }, true);
            }";


        public void ScrollToElementWithLineNo(int lineNo)
        {
            if (!IsInitialized()) return;
            if (lineNo <= 0) lineNo = 0;
            ExecuteWebviewScript(async () =>
            {
                await webView.ExecuteScriptAsync(string.Format(scrollScript, lineNo));
            });
        }

        public void SetContent(string content, string body, string style, string currentDocumentPath)
        {
            if (!IsInitialized()) return;

            // Untitled documents have no path. Path.GetDirectoryName(null)
            // returns null, and calling Replace on it used to throw and leave
            // the preview stuck on the previous content.
            var currentPath = string.IsNullOrEmpty(currentDocumentPath)
                ? null
                : Path.GetDirectoryName(currentDocumentPath);
            if (!string.IsNullOrEmpty(currentPath))
            {
                var replaceFileMapping = "file:///" + currentPath.Replace('\\', '/');
                content = content.Replace(replaceFileMapping, virtualHostProtocol + virtualHostName);
                body = body.Replace(replaceFileMapping, virtualHostProtocol + virtualHostName);
            }

            var fullReload = false;
            if (forceFullReload)
            {
                forceFullReload = false;
                fullReload = true;
            }
            if (this.currentDocumentPath != currentDocumentPath)
            {
                if (!string.IsNullOrEmpty(currentPath))
                {
                    ExecuteWebviewAction(new Action(() =>
                    {
                        webView.CoreWebView2.SetVirtualHostNameToFolderMapping(virtualHostName, currentPath, CoreWebView2HostResourceAccessKind.Allow);
                    }));
                }
                this.currentDocumentPath = currentDocumentPath;
                fullReload = true;
            }

            // Detect the actual outline DOM element, not the string "outline-sidebar":
            // the outline CSS rules (.outline-sidebar {...}) are embedded in every page via
            // the style placeholder, so a bare substring check is always true and the toggle
            // would never force a full reload.
            var pageHasOutline = content.Contains("<nav id=\"outline-sidebar\"");
            if (!fullReload && this.currentPageHasOutline != pageHasOutline)
            {
                fullReload = true;
            }
            this.currentPageHasOutline = pageHasOutline;

            if (!fullReload && currentBody != null && currentStyle != null)
            {
                if (currentBody != body)
                {
                    currentBody = body;
                    ExecuteWebviewScript(async () =>
                    {
                        await webView.ExecuteScriptAsync(
                            "(function(){var om=document.getElementById('outline-main');if(om){om.innerHTML='" + HttpUtility.JavaScriptStringEncode(currentBody) + "';if(window.buildOutline)window.buildOutline();}else{document.body.innerHTML='" + HttpUtility.JavaScriptStringEncode(currentBody) + "';}})();" +
                            "if(typeof mermaid!=='undefined'){mermaid.run();}"
                        );
                        await webView.ExecuteScriptAsync(checkboxToggleScript);
                        await webView.ExecuteScriptAsync(radioToggleScript);
                    });
                }
                if (currentStyle != style)
                {
                    currentStyle = style;
                    ExecuteWebviewScript(async () =>
                    {
                        // Target the style node by id instead of assuming the
                        // last head child is a style element.
                        await webView.ExecuteScriptAsync(
                            "(function(){var s=document.getElementById('md-preview-style');" +
                            "if(!s){s=document.createElement('style');s.id='md-preview-style';s.type='text/css';document.head.appendChild(s);}" +
                            "s.textContent='" + HttpUtility.JavaScriptStringEncode(currentStyle) + "';})();"
                            );
                    });
                }
            }
            else
            {
                currentBody = body;
                currentStyle = style;
                ExecuteWebviewAction(new Action(() =>
                {
                    webView.NavigateToString(content);
                }));
            }
        }

        public void SetZoomLevel(int zoomLevel)
        {
            if (!IsInitialized()) return;
            double zoomFactor = ConvertToZoomFactor(zoomLevel);
            ExecuteWebviewAction(new Action(() =>
            {
                if (webView.ZoomFactor != zoomFactor)
                    webView.ZoomFactor = zoomFactor;

            }));
        }

        private double ConvertToZoomFactor(int zoomLevel)
        {
            double zoomFactor = Convert.ToDouble(zoomLevel) / 100;
            return zoomFactor;
        }

        void OnWebBrowser_NavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            var navUri = e.Uri.ToString();

            // Same-document fragment navigations (#anchor links) on our own
            // pages. An external URL that happens to carry a '#fragment'
            // must not qualify, so the origins are checked explicitly.
            if (navUri.StartsWith("about:blank#")
                || (navUri.StartsWith("data:") && navUri.Contains("#"))
                || (navUri.StartsWith(virtualHostProtocol + virtualHostName) && navUri.Contains("#")))
                return;

            if (navUri.StartsWith("about:blank"))
            {
                e.Cancel = true;
            }
            else if (navUri.StartsWith("data:"))
            {
                // NavigateToString delivery — allow.
            }
            else if (navUri.StartsWith(virtualHostProtocol + virtualHostName))
            {
                // Link to a file next to the document: open it in Notepad++.
                e.Cancel = true;
                var currentPath = Path.GetDirectoryName(currentDocumentPath);
                if (!string.IsNullOrEmpty(currentPath) && openLocalFileInNppAction != null)
                {
                    var localUri = navUri.Replace(virtualHostProtocol + virtualHostName, currentPath);
                    var fragmentPos = localUri.IndexOf('#');
                    if (fragmentPos >= 0) localUri = localUri.Substring(0, fragmentPos);
                    openLocalFileInNppAction(Uri.UnescapeDataString(localUri));
                }
            }
            else
            {
                // Never navigate the preview panel away: it has no address
                // bar and no back button, so the user would be stuck on a
                // foreign page (which also runs inside our WebMessage bridge).
                // Cancel and hand http(s)/mailto to the system browser;
                // everything else (file://, unknown and OS protocol handlers)
                // is cancelled without execution.
                e.Cancel = true;
                forceFullReload = true;
                if (navUri.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    || navUri.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    || navUri.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        using (Process.Start(
                            new ProcessStartInfo(navUri) { UseShellExecute = true })) { }
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }

        public string GetRenderingEngineName()
        {
            return "EDGE";
        }


        private void ExecuteWebviewAction(Action action)
        {
            try
            {
                if (webView != null)
                    webView.Invoke(action);
            }
            catch (Exception ex)
            {
                ReportStatus("Preview error: " + ex.Message);
            }
        }

        private void ReportStatus(string message)
        {
            try
            {
                StatusTextChangedAction?.Invoke(message);
            }
            catch (Exception)
            {
                // The host form may already be closing; never throw from an
                // error-reporting path.
            }
        }

        private void ExecuteWebviewScript(Func<Task> asyncAction)
        {
            // An async void lambda posted to the UI thread escapes the try/catch
            // above once it awaits. Observe its exception here so a failed
            // script does not crash the host process.
            ExecuteWebviewAction(new Action(async () =>
            {
                try
                {
                    await asyncAction();
                }
                catch (Exception ex)
                {
                    ReportStatus("Preview script error: " + ex.Message);
                }
            }));
        }

        public bool IsInitialized()
        {
            return webViewInitialized && webView != null;
        }

        Dictionary<string, int> scrollYForFilename = new Dictionary<string, int>();
        bool blockScrollUpdates = true;

        private void WebView_WebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            string message = e.TryGetWebMessageAsString();

            var splittedParams = message.Split(';');
            if (splittedParams.Length > 1)
            {
                string action = splittedParams[0];
                if (action == "scrollEndUpdate" && !blockScrollUpdates)
                {
                    if (string.IsNullOrEmpty(currentDocumentPath)) return;
                    try
                    {
                        var scrolly = int.Parse(splittedParams[1].Split('.')[0]);
                        if (scrollYForFilename.ContainsKey(currentDocumentPath))
                        {
                            scrollYForFilename[currentDocumentPath] = scrolly;
                        }
                        else
                        {
                            scrollYForFilename.Add(currentDocumentPath, scrolly);
                        }
                    }
                    catch (Exception ex)
                    {
                    }
                }
                else if (action == "checkboxToggle")
                {
                    try
                    {
                        int lineNo = int.Parse(splittedParams[1]);
                        if (CheckboxToggleAction != null)
                        {
                            CheckboxToggleAction(lineNo);
                        }
                    }
                    catch (Exception ex)
                    {
                    }
                }
                else if (action == "radioToggle")
                {
                    try
                    {
                        int lineNo = int.Parse(splittedParams[1]);
                        if (RadioToggleAction != null)
                        {
                            RadioToggleAction(lineNo);
                        }
                    }
                    catch (Exception ex)
                    {
                    }
                }
            }
        }

        public void CurrentDocumentRenamed(string newDocumentPath)
        {
            if (!string.IsNullOrEmpty(currentDocumentPath) && scrollYForFilename.ContainsKey(currentDocumentPath))
            {
                var scrollY = scrollYForFilename[currentDocumentPath];
                scrollYForFilename.Remove(currentDocumentPath);
                if (!string.IsNullOrEmpty(newDocumentPath))
                {
                    scrollYForFilename[newDocumentPath] = scrollY;
                }
            }

            currentDocumentPath = newDocumentPath;
        }

        public void StopScrollPositionTracking()
        {
            blockScrollUpdates = true;
        }

        public void ExportToPdf(string filePath)
        {
            if (!IsInitialized()) return;
            ExecuteWebviewScript(async () =>
            {
                await webView.CoreWebView2.PrintToPdfAsync(filePath);
            });
        }

    }
}
