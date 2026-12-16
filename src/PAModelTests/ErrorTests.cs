// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Microsoft.PowerPlatform.Formulas.Tools;
using Microsoft.PowerPlatform.Formulas.Tools.IO;
using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace PAModelTests;

[TestClass]
public class ErrorTests
{
    public static string PathToValidMsapp = Path.Combine(Environment.CurrentDirectory, "Apps", "MyWeather.msapp");
    public static string PathMissingMsapp = Path.Combine(Environment.CurrentDirectory, "Missing", "Missing.msapp");
    public static string PathMissingDir = Path.Combine(Environment.CurrentDirectory, "MissingDirectory");
    public static int counter;

    public TestContext TestContext { get; set; }

    [TestMethod]
    public void OpenCorruptedMsApp()
    {
        // Empty stream is invalid document, should generate a Read error.
        using var ms = new MemoryStream();

        (var doc, var errors) = CanvasDocument.LoadFromMsapp(ms);
        errors.HasErrors.Should().BeTrue();
        doc.Should().BeNull();
    }

    [TestMethod]
    public void OpenMissingMsApp()
    {
        (var doc, var errors) = CanvasDocument.LoadFromMsapp(PathMissingMsapp);
        errors.HasErrors.Should().BeTrue();
        doc.Should().BeNull();
    }

    [TestMethod]
    public void OpenBadSources()
    {
        // Common error can be mixing up arguments. Ensure that we detect passing a valid msapp as a source param.
        File.Exists(PathToValidMsapp).Should().BeTrue();

        (var doc, var errors) = CanvasDocument.LoadFromSources(PathToValidMsapp);
        errors.HasErrors.Should().BeTrue();
        doc.Should().BeNull();
    }

    [TestMethod]
    public void OpenMissingSources()
    {
        (var doc, var errors) = CanvasDocument.LoadFromSources(PathMissingDir);
        errors.HasErrors.Should().BeTrue();
        doc.Should().BeNull();
    }

    [TestMethod]
    public void BadWriteDir()
    {
        string path = null;

        // should throw on null
        Assert.ThrowsExactly<DocumentException>(() => DirectoryWriter.EnsureFileDirExists(path));
    }

    [TestMethod]
    [DataRow(@"Assets\..\..\..\added.txt")]
    [DataRow(@"..\..\added.txt")]
    [DataRow(@"Assets/../../added.txt")]
    [DataRow(@"Assets\.\added.png")]
    public void LoadMsAppWithInvalidEntryPath(string entryName)
    {
        using var tempDir = new TempDir();
        Directory.CreateDirectory(tempDir.Dir);
        var msappPath = Path.Combine(tempDir.Dir, "app.msapp");
        File.Copy(PathToValidMsapp, msappPath);

        using (var stream = new FileStream(msappPath, FileMode.Open, FileAccess.ReadWrite))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update))
        {
            using var writer = new StreamWriter(zip.CreateEntry(entryName).Open());
            writer.Write("content");
        }

        (var doc, var errors) = CanvasDocument.LoadFromMsapp(msappPath);

        doc.Should().BeNull();
        errors.Should().Contain(e => e.Code == ErrorCode.CantReadMsApp && e.Message.Contains(entryName));
    }

    [TestMethod]
    public void DirectoryWriterRejectsPathsOutsideDirectory()
    {
        using var tempDir = new TempDir();
        var outputDir = Path.Combine(tempDir.Dir, "a", "output");
        var errors = new ErrorContainer();
        var writer = new DirectoryWriter(outputDir, errors);

        Assert.ThrowsExactly<DocumentException>(() => writer.WriteAllBytes("Assets", new FilePath("..", "..", "added.bin"), [1, 2, 3]));
        Assert.ThrowsExactly<DocumentException>(() => writer.WriteAllText("Other", new FilePath("..", "..", "output2", "added.txt"), "text"));
        Assert.ThrowsExactly<DocumentException>(() => writer.WriteAllText("", Path.Combine(tempDir.Dir, "added.txt"), "text"));
        Assert.ThrowsExactly<DocumentException>(() => writer.WriteAllBytes("Assets", new FilePath("Images", ".."), [1, 2, 3]));

        errors.Should().HaveCount(4).And.OnlyContain(e => e.Code == ErrorCode.ValidationError);
        Directory.Exists(tempDir.Dir).Should().BeFalse("nothing should have been written");

        // Paths within the directory continue to work.
        writer.WriteAllText("Src", new FilePath("sub", "file.txt"), "text");
        File.ReadAllText(Path.Combine(outputDir, "Src", "sub", "file.txt")).Should().Be("text");
    }

    [TestMethod]
    public void SaveToSourcesWithInvalidAssetPath()
    {
        using var tempDir = new TempDir();
        var sourcesDir = Path.Combine(tempDir.Dir, "a", "sources");

        (var doc, var loadErrors) = CanvasDocument.LoadFromMsapp(PathToValidMsapp);
        loadErrors.HasErrors.Should().BeFalse();
        var assetName = new FilePath("..", "..", "added.txt");
        doc._assetFiles.Add(assetName, new FileEntry { Name = assetName, RawBytes = [1, 2, 3] });

        var errors = doc.SaveToSources(sourcesDir);

        errors.Should().Contain(e => e.Code == ErrorCode.ValidationError);
        Directory.EnumerateFiles(tempDir.Dir, "added.txt", SearchOption.AllDirectories).Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("complexChanged1.json", "complexChanged2.json", "complexChangedOutput.txt")]
    [DataRow("complexAdded1.json", "complexAdded2.json", "complexAddedOutput.txt")]
    [DataRow("complexRemoved1.json", "complexRemoved2.json", "complexRemovedOutput.txt")]
    [DataRow("simpleChanged1.json", "simpleChanged2.json", "simpleChangedOutput.txt")]
    [DataRow("simpleAdded1.json", "simpleAdded2.json", "simpleAddedOutput.txt")]
    [DataRow("simpleRemoved1.json", "simpleRemoved2.json", "simpleRemovedOutput.txt")]
    [DataRow("emptyNestedArray1.json", "emptyNestedArray2.json", "emptyNestedArrayOutput.txt")]
    [DataRow("simpleArray1.json", "simpleArray2.json", "simpleArrayOutput.txt")]
    [DataRow("rulesChanged1.json", "rulesChanged2.json", "rulesChangedOutput.txt")]
    [DataRow("dynamicPropertiesChanged1.json", "dynamicPropertiesChanged2.json", "dynamicPropertiesChangedOutput.txt")]
    [DataRow("childrenChanged1.json", "childrenChanged2.json", "childrenChangedOutput.txt")]

    public void TestJSONValueChanged(string file1, string file2, string file3)
    {
        var jsonOptions = new JsonDocumentOptions()
        {
            CommentHandling = JsonCommentHandling.Skip, // so we can add comments in the test files to explain the test case
        };

        var path1 = Path.Combine(Environment.CurrentDirectory, "TestData", file1);
        var path2 = Path.Combine(Environment.CurrentDirectory, "TestData", file2);
        var path3 = Path.Combine(Environment.CurrentDirectory, "TestData", file3);

        var errorContainer = new ErrorContainer();

        var jsonString1 = File.ReadAllBytes(path1);
        var jsonString2 = File.ReadAllBytes(path2);

        var jsonDictionary1 = MsAppTest.FlattenJson(jsonString1, jsonOptions);
        var jsonDictionary2 = MsAppTest.FlattenJson(jsonString2, jsonOptions);

        // IsMismatched on mismatched files
        MsAppTest.CheckPropertyChangedRemoved(file1, jsonDictionary1, jsonDictionary2, errorContainer);
        MsAppTest.CheckPropertyAdded(file1, jsonDictionary1, jsonDictionary2, errorContainer);

        // Confirm that the unit tests have the expected output
        var errorContainerString = errorContainer.ToString();
        TestContext.WriteLine(errorContainerString);
        errorContainerString.Should().Be(File.ReadAllText(path3));
    }

    [TestMethod]
    [DataRow("ImageApp_SwitchNames.msapp", "ImageApp.msapp")]
    [DataRow("ImageApp.msapp", "ImageApp_SwitchNames.msapp")]
    public void CompareChecksumImageNotReadAsJSONTest(string app1, string app2)
    {
        var pathToZip1 = Path.Combine(Environment.CurrentDirectory, "Apps", app1);
        var pathToZip2 = Path.Combine(Environment.CurrentDirectory, "Apps", app2);

        // When there's a file content mismatch on non-JSON files,
        // we must throw an error and not use JSON to compare non JSON-files
        var exception = Assert.ThrowsExactly<ArgumentException>(() => MsAppTest.Compare(pathToZip1, pathToZip2));
        exception.Message.Should().Be("Mismatch detected in non-Json properties: Assets\\Images\\1556681b-11bd-4d72-9b17-4f884fb4b465.png");
    }
}
