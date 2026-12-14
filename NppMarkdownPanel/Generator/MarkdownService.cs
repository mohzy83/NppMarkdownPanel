using NppMarkdownPanel.Generator;
using PanelCommon;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace NppMarkdownPanel.Generator
{
    public class MarkdownService
    {
        private const string INPUT_FILENAME_PLACEHOLDER = "%inputfile%";
        private const string OUTPUT_FILENAME_PLACEHOLDER = "%outputfile%";
        private const int ProcessorTimeoutMilliseconds = 30000;

        private IMarkdownGenerator markdownGenerator;

        public string PreProcessorCommandFilename { get; set; }
        public string PreProcessorArguments { get; set; }
        public string PostProcessorCommandFilename { get; set; }
        public string PostProcessorArguments { get; set; }

        public MarkdownService(IMarkdownGenerator markdownGenerator)
        {
            this.markdownGenerator = markdownGenerator;
        }

        public string ConvertToHtml(string markDownText, string filepath, bool supportEscapeCharsInUris)
        {
            var input = executeExternalProcessor(PreProcessorCommandFilename, PreProcessorArguments, markDownText);
            var html = markdownGenerator.ConvertToHtml(input, filepath, supportEscapeCharsInUris);
            return executeExternalProcessor(PostProcessorCommandFilename, PostProcessorArguments, html);
        }

        private string executeExternalProcessor(string commandFilename, string arguments, string input)
        {
            string result = input;
            if (!string.IsNullOrEmpty(commandFilename) && !string.IsNullOrEmpty(arguments))
            {
                var inputTempfilename = Path.GetTempFileName();
                var outputTempfilename = Path.GetTempFileName();
                try
                {
                    File.WriteAllText(inputTempfilename, input);
                    string argumentsWithResolvedPlaceholders = arguments;
                    argumentsWithResolvedPlaceholders = argumentsWithResolvedPlaceholders.Replace(INPUT_FILENAME_PLACEHOLDER, "\"" + inputTempfilename + "\"");
                    argumentsWithResolvedPlaceholders = argumentsWithResolvedPlaceholders.Replace(OUTPUT_FILENAME_PLACEHOLDER, "\"" + outputTempfilename + "\"");

                    using (var process = new System.Diagnostics.Process())
                    {
                        var startInfo = new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = commandFilename,
                            Arguments = argumentsWithResolvedPlaceholders,
                            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
                        };
                        process.StartInfo = startInfo;
                        process.Start();

                        // A hung external tool used to block the render task
                        // forever, leaving the preview stale with no feedback.
                        if (!process.WaitForExit(ProcessorTimeoutMilliseconds))
                        {
                            try { process.Kill(); } catch (Exception) { }
                            throw new TimeoutException("External processor did not finish within " +
                                (ProcessorTimeoutMilliseconds / 1000) + " seconds");
                        }
                    }

                    if (File.Exists(outputTempfilename))
                    {
                        result = File.ReadAllText(outputTempfilename);
                    }
                }
                catch (Exception e)
                {
                    result = string.Format("Error executing Pre/Postprocessor [{0}] with arguments [{1}]: {2}",
                        commandFilename, arguments, e.Message);
                }
                finally
                {
                    try
                    {
                        File.Delete(inputTempfilename);
                        File.Delete(outputTempfilename);
                    } catch (Exception)
                    {

                    }
                }

            }
            return result;
        }

    }
}
