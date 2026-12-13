using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Aibou.GameTest;

/// <summary>
/// Writes CI-compatible JUnit XML test reports (<c>&lt;testsuite&gt;</c> / <c>&lt;testcase&gt;</c> / <c>&lt;failure&gt;</c>) from <see cref="GameTestResult"/> collections.
/// </summary>
public static class GameTestJUnitWriter
{
    /// <summary>
    /// Formats <paramref name="results"/> as a JUnit XML string.
    /// </summary>
    /// <param name="results">The ordered collection of game test results.</param>
    /// <param name="suiteName">The logical test suite name emitted on the root <c>&lt;testsuite&gt;</c> element.</param>
    /// <returns>The UTF-8 XML report string.</returns>
    public static string WriteToString(IReadOnlyList<GameTestResult> results, string suiteName = "Aibou.GameTest")
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentException.ThrowIfNullOrWhiteSpace(suiteName);

        XDocument document = BuildDocument(results, suiteName);
        var settings = new XmlWriterSettings
        {
            Indent = true,
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            OmitXmlDeclaration = false,
        };

        using var memory = new MemoryStream();
        using (var writer = XmlWriter.Create(memory, settings))
        {
            document.Save(writer);
        }

        return Encoding.UTF8.GetString(memory.ToArray());
    }

    /// <summary>
    /// Writes <paramref name="results"/> as a JUnit XML file at <paramref name="filePath"/>, creating parent directories if needed.
    /// </summary>
    /// <param name="results">The ordered collection of game test results.</param>
    /// <param name="filePath">The destination XML file path.</param>
    /// <param name="suiteName">The logical test suite name emitted on the root <c>&lt;testsuite&gt;</c> element.</param>
    public static void WriteToFile(IReadOnlyList<GameTestResult> results, string filePath, string suiteName = "Aibou.GameTest")
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(suiteName);

        string? directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(filePath, WriteToString(results, suiteName), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static XDocument BuildDocument(IReadOnlyList<GameTestResult> results, string suiteName)
    {
        int failures = 0;
        double totalMs = 0.0;

        for (int i = 0; i < results.Count; i++)
        {
            GameTestResult result = results[i];
            if (!result.Passed)
            {
                failures++;
            }

            totalMs += result.ElapsedMilliseconds;
        }

        var suite = new XElement(
            "testsuite",
            new XAttribute("name", suiteName),
            new XAttribute("tests", results.Count.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("failures", failures.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("errors", "0"),
            new XAttribute("time", (totalMs / 1000.0).ToString("F3", CultureInfo.InvariantCulture)));

        for (int i = 0; i < results.Count; i++)
        {
            GameTestResult result = results[i];
            var testCase = new XElement(
                "testcase",
                new XAttribute("name", result.TestName),
                new XAttribute("classname", suiteName),
                new XAttribute("time", (result.ElapsedMilliseconds / 1000.0).ToString("F3", CultureInfo.InvariantCulture)));

            if (!result.Passed)
            {
                string message = result.FailureMessage ?? "Game test failed.";
                string details = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Failed after {result.TicksExecuted} ticks: {message}");

                testCase.Add(new XElement(
                    "failure",
                    new XAttribute("message", message),
                    new XAttribute("type", nameof(GameTestFailureException)),
                    details));
            }

            suite.Add(testCase);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", null), suite);
    }
}
