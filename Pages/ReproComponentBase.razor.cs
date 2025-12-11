using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.JavaScript;
using System.Text;

namespace BlazorWasm.Components
{
    public partial class ReproComponentBase : ComponentBase
    {
        [Inject]
        public IJSRuntime? JSRuntime { get; set; }
        public required int[] ids;
        private static readonly Dictionary<int, (FormattedTextMetrics metrics, double maxWidth)> TextMetrics = [];
        private static IJSInProcessRuntime? interop;
        static int nextId = 0;
        private static CancellationTokenSource cancellationTokenSource;
        
        // edit these to customize the repro
        public const bool enableCornerPaths = false;
        public const bool enableTransformations = true;
        public const int maxIterations = 9999;
        private const int displayHeight = 1080;
        private const int displayWidth = 1920;
        private const int HorizontalPadding = 2;
        private const int VerticalPadding = 2;
        private const int HorizontalMargin = 2;
        private const int VerticalMargin = 2;
        private const int displaySwitchDelayMs = 10000;
        private const int textUpdateDelay = 100;
        private static readonly int fontSize = 11;
        private const int maxValue = 98;
        private uint cycleCounter;
        private int textCount;
        public static bool displaySwitching;
        /* Normal flow
         * 1. OnDrawText
         * 2. GetCachedTextMetrics
         *      a. no metrics -> CacheTextMetrics
         *          I. Pass the properties of the FormattedText to JS (interop)
         *          II. JS will create a text in the invisible measurement div and return the metrics. Also handles multiline and more
         * DrawText adds the necessary information to the C# object so that it can be converted to HTML
         * If initial drawing SetSvgContent will be called from OnLoadCompleted
         * If updated UpdateGroupsContent is called from Render loop
         * */

        protected void OnInitialized(int textCount)
        {
            base.OnInitialized();
            if (JSRuntime != null && interop == null)
            {
                interop = (IJSInProcessRuntime)JSRuntime;
            }

            this.textCount = textCount;
            Task.Run(() => StartRepro());

        }

        protected static void ToggleDisplaySwitching()
        {
            displaySwitching = !displaySwitching;
            ToggleDisplaySwitch(displaySwitchDelayMs);
        }

        public async Task StartRepro()
        {
            if (JSRuntime == null)
                return;

            interop?.InvokeVoid("graphics.initializeShadowDOM");
            cancellationTokenSource?.Cancel();
            cancellationTokenSource = new CancellationTokenSource();
            var token = cancellationTokenSource.Token;

            await LoadDisplay();
            _ = Task.Run(async () => await RunDisplayIterations(token), token);
        }

        private async Task RunDisplayIterations(CancellationToken token)
        {
            try
            {
                for (int i = 0; i < maxIterations && !token.IsCancellationRequested; i++)
                {
                    await UpdateDisplayTexts().ConfigureAwait(false);
                    await Task.Delay(textUpdateDelay, token);
                }
            }
            catch (OperationCanceledException)
            {
                // Operation was cancelled, no action needed
            }
        }

        private async Task LoadDisplay()
        {
            RegenerateIdsForDisplay(this.textCount);
            var svgContent = GenerateDisplaySvg(this.textCount);
            await InvokeAsync(() =>
            {
                SetSvgContent(svgContent, displayWidth, displayHeight, string.Empty);
            });
        }

        private void RegenerateIdsForDisplay(int count)
        {
            ids = new int[count];

            for (int i = 0; i < count; i++)
            {
                ids[i] = nextId++;
            }
        }

        private static void CacheTextMetricsForItem(int id, string text)
        {
            if (string.IsNullOrEmpty(text) || !OperatingSystem.IsBrowser())
                return;

            var jsObject = CalculateTextMetrics(text, "Arial", fontSize, 400, "normal", 0, 0, 12 * 1.2, 12);
            var metrics = new FormattedTextMetrics()
            {
                Width = jsObject.GetPropertyAsDouble("width"),
                Height = jsObject.GetPropertyAsDouble("height"),
                BaseLine = jsObject.GetPropertyAsDouble("baseLine"),
                LineHeight = jsObject.GetPropertyAsDouble("lineHeight"),
                FormattedString = jsObject.GetPropertyAsString("formattedString")
            };
            jsObject.Dispose();

            TextMetrics[id] = (metrics, 0d);
        }

        [JSImport("globalThis.graphics.calculateTextMetrics")]
        internal static partial JSObject CalculateTextMetrics(string formattedText, string fontFamilyName, double formattedTextSize, int fontWeight, string fontStyle, double maxTextWidth, double maxTextHeight, double lineHeight, double baseLine);


        [JSImport("globalThis.graphics.setGroupsContent")]
        internal static partial void SetGroupsContent(string[] itemsKeys, string[] itemValues);

        [JSImport("globalThis.graphics.setSVGContent")]
        public static partial void SetSvgContent(string data, double width, double height, string brushDef);

        [JSImport("globalThis.graphics.toggleDisplaySwitch")]
        internal static partial void ToggleDisplaySwitch(int delay);

        private List<TextElementInfo> CalculateTextLayout(int textCount, string[] textContents)
        {
            List<TextElementInfo> elements = new(textCount);
            int currentX = HorizontalMargin;
            int currentY = 0;
            int maxHeightInRow = 0;

            for (int i = 0; i < textCount; i++)
            {
                int id = ids[i];
                string text;

                if (textContents != null && i < textContents.Length)
                {
                    text = textContents[i];
                }
                else
                {
                    text = $"{i}: {cycleCounter % maxValue}";
                    cycleCounter++;
                }

                // Cache metrics for this text
                CacheTextMetricsForItem(id, text);

                if (TextMetrics.TryGetValue(id, out var metrics))
                {
                    var textWidth = metrics.metrics.Width + HorizontalPadding;
                    var textHeight = metrics.metrics.Height + VerticalPadding;

                    // Check for line wrapping
                    if (currentX > HorizontalMargin && (currentX + textWidth > displayWidth - HorizontalMargin))
                    {
                        currentX = HorizontalMargin;
                        currentY += maxHeightInRow + VerticalMargin;
                        maxHeightInRow = 0;
                    }

                    // Create text element info
                    var element = new TextElementInfo
                    {
                        Id = id,
                        Content = text,
                        X = currentX,
                        Y = currentY,
                        Width = textWidth,
                        Height = textHeight
                    };

                    elements.Add(element);

                    // Update layout tracking variables
                    maxHeightInRow = Math.Max(maxHeightInRow, (int)textHeight);
                    currentX += (int)textWidth;
                }

                TextMetrics.Remove(id);
            }

            return elements;
        }

        private static string GenerateSvgContent(List<TextElementInfo> elements, bool isFirstDisplay)
        {
            var sb = new StringBuilder();
            var sw = Stopwatch.StartNew();
            sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{displayWidth}\" height=\"{displayHeight}\">");
            sb.Append($"<rect width=\"{displayWidth}\" height=\"{displayHeight}\" fill=\"{(isFirstDisplay ? "#f0f0f0" : "#e0e0e0")}\" />");

            sb.Append("<defs>");
            foreach (var element in elements)
            {
                sb.Append(element.GetClipPathDefinition());
            }
            sb.Append("</defs>");

            foreach (var element in elements)
            {
                sb.Append(element.GetSvgElement());
                if (enableCornerPaths)
                    sb.Append(element.GetCornerPaths());
            }

            sb.Append("</svg>");
            Console.WriteLine($"SVG generation took {sw.ElapsedMilliseconds} ms for {elements.Count} elements.");
            return sb.ToString();
        }

        private string GenerateDisplaySvg(int textCount)
        {
            TextMetrics.Clear();
            // Pre-generate all text content
            string[] textContents = new string[textCount];
            for (int i = 0; i < textCount; i++)
            {
                textContents[i] = $"{i}: {cycleCounter % maxValue}";
                cycleCounter++;
            }

            var elements = CalculateTextLayout(textCount, textContents);
            var isFirstDisplay = textCount % 2500 == 0;
            return GenerateSvgContent(elements, isFirstDisplay);
        }

        private async Task UpdateDisplayTexts()
        {
           
            // Create arrays for the text updates
            string[] itemKeys = new string[textCount];
            string[] itemValues = new string[textCount];

            // Generate new text content
            for (int i = 0; i < this.textCount; i++)
            {
                int index = ids[i];
                string newText = $"{i}: {cycleCounter % maxValue}";
                cycleCounter++;
                CacheTextMetricsForItem(index, newText);
                TextMetrics.Remove(index); // useless work, in reality we should use it
                
                // Just update the item keys and values without recalculating positions
                itemKeys[i] = $"text_{index}";
                itemValues[i] = newText;
            }

            await InvokeAsync(() =>
            {
                SetGroupsContent(itemKeys, itemValues);
            });
        }

        private class TextElementInfo
        {
            public int Id { get; set; }
            public string Content { get; set; } = string.Empty;
            public int X { get; set; }
            public int Y { get; set; }
            public double Width { get; set; }
            public double Height { get; set; }

            // Add transformation matrix parameters
            private double RotationAngle => Id % 4 * 0.5; // Small rotation based on ID
            private double ScaleX => 1 + (Id % 3 * 0.05); // Slight scaling between 1 and 1.1
            private double ScaleY => 1 + (Id % 5 * 0.03); // Slight scaling between 1 and 1.12

            public string GetTransformMatrix()
            {
                // For SVG: matrix(a,b,c,d,e,f) represents:
                // | a c e |
                // | b d f |
                // | 0 0 1 |

                // Calculate matrix components for rotation around element center and scaling
                double radians = RotationAngle * Math.PI / 180;
                double cos = Math.Cos(radians);
                double sin = Math.Sin(radians);

                // Center point for transformations
                double cx = X + Width / 2;
                double cy = Y + Height / 2;

                // Matrix components
                double a = ScaleX * cos;
                double b = ScaleX * sin;
                double c = -ScaleY * sin;
                double d = ScaleY * cos;

                // Calculate translation components to keep element centered at its position
                double e = cx - (a * cx + c * cy);
                double f = cy - (b * cx + d * cy);

                // Return the SVG transform attribute
                return $"matrix({a:F6},{b:F6},{c:F6},{d:F6},{e:F6},{f:F6})";
            }

            public string GetSvgAttributes()
            {
                string color = Id % 2 == 0 ? "#333333" : "#0066cc";
                return $"x=\"{X}\" y=\"{Y}\" font-family=\"Arial\" font-size=\"{fontSize}px\" " +
                       $"font-weight=\"400\" font-style=\"normal\" dominant-baseline=\"text-before-edge\" " +
                       $"text-anchor=\"start\" fill=\"{color}\" fill-opacity=\"1\" class=\"nstext\"";
            }

            public string GetSvgElement()
            {
                if (enableTransformations)
                {
                    return $"<g id=\"group_{Id}\" transform=\"{GetTransformMatrix()}\">" +
                           $"<text id=\"text_{Id}\" clip-path=\"url(#clip_{Id})\" {GetSvgAttributes()}>{Content}</text>" +
                           $"</g>";
                }
                else
                {
                    return $"<g id=\"group_{Id}\">" +
                           $"<text id=\"text_{Id}\" clip-path=\"url(#clip_{Id})\" {GetSvgAttributes()}>{Content}</text>" +
                           $"</g>";
                }
            }

            public string GetClipPathDefinition()
            {
                string pathData = $"M{X},{Y} H{X + Width} V{Y + Height} H{X} Z";
                if (enableTransformations)
                    return $"<clipPath id=\"clip_{Id}\"><path d=\"{pathData}\" transform=\"{GetTransformMatrix()}\" /></clipPath>";
                else
                    return $"<clipPath id=\"clip_{Id}\"><path d=\"{pathData}\" /></clipPath>";
            }

            public string GetCornerPaths()
            {
                // Define small corner paths
                double cornerSize = 2; // Adjust size as needed
                string topLeft = $"M{X},{Y} h{cornerSize} v{cornerSize} h{-cornerSize} Z";
                string topRight = $"M{X + Width - cornerSize},{Y} h{cornerSize} v{cornerSize} h{-cornerSize} Z";
                string bottomLeft = $"M{X},{Y + Height - cornerSize} h{cornerSize} v{cornerSize} h{-cornerSize} Z";
                string bottomRight = $"M{X + Width - cornerSize},{Y + Height - cornerSize} h{cornerSize} v{cornerSize} h{-cornerSize} Z";

                return $"<g id=\"corners_{Id}\">" +
                       $"<path d=\"{topLeft}\" fill=\"#ff0000\" />" +
                       $"<path d=\"{topRight}\" fill=\"#00ff00\" />" +
                       $"<path d=\"{bottomLeft}\" fill=\"#0000ff\" />" +
                       $"<path d=\"{bottomRight}\" fill=\"#ffff00\" />" +
                       $"</g>";
            }
        }

        public class FormattedTextMetrics
        {
            public double Width { get; set; }

            public double Height { get; set; }

            public double BaseLine { get; set; }

            public string FormattedString { get; set; } = string.Empty;

            public double LineHeight { get; set; }
        }
    }
}

