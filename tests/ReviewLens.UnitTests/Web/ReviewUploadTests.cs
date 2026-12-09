using ReviewLens.Web.Reviews;

namespace ReviewLens.UnitTests.Web;

public sealed class ReviewUploadTests
{
    [Theory]
    [InlineData("OrderService.cs", UploadKind.Code)]
    [InlineData("ORDER.CS", UploadKind.Code)]
    [InlineData("Orders.csproj", UploadKind.ProjectFile)]
    [InlineData(".editorconfig", UploadKind.EditorConfig)]
    [InlineData("editorconfig", UploadKind.EditorConfig)]
    [InlineData("team.editorconfig", UploadKind.EditorConfig)]
    [InlineData("Orders.sln", UploadKind.Unsupported)]
    [InlineData("notes.txt", UploadKind.Unsupported)]
    [InlineData("Program.csx", UploadKind.Unsupported)]
    public void Classify_ByFileName(string fileName, UploadKind expected)
    {
        Assert.Equal(expected, ReviewUpload.Classify(fileName));
    }

    [Fact]
    public void Add_SameFileNameIgnoringCase_ReplacesExistingFile()
    {
        var upload = new ReviewUpload();
        upload.Add(new UploadedFile("OrderService.cs", "class A { }"));

        var note = upload.Add(new UploadedFile("orderservice.cs", "class B { }"));

        Assert.NotNull(note);
        var file = Assert.Single(upload.CodeFiles);
        Assert.Equal("class B { }", file.Content);
    }

    [Fact]
    public void Add_MoreThanMaxFiles_RejectsExtraFile()
    {
        var upload = new ReviewUpload();
        for (var i = 0; i < ReviewUpload.MaxFiles; i++)
        {
            Assert.Null(upload.Add(new UploadedFile($"File{i}.cs", "class A { }")));
        }

        var note = upload.Add(new UploadedFile("Extra.cs", "class A { }"));

        Assert.Contains("最多", note);
        Assert.Equal(ReviewUpload.MaxFiles, upload.CodeFiles.Count);
    }

    [Fact]
    public void Add_CodeOverLimitOrEmpty_IsRejected()
    {
        var upload = new ReviewUpload();

        Assert.NotNull(upload.Add(new UploadedFile("Big.cs", new string('a', ReviewUpload.MaxCodeLength + 1))));
        Assert.NotNull(upload.Add(new UploadedFile("Empty.cs", "  \n")));
        Assert.Empty(upload.CodeFiles);
    }

    [Fact]
    public void Add_SecondProjectFile_ReplacesFirst()
    {
        var upload = new ReviewUpload();
        Assert.Null(upload.Add(new UploadedFile("A.csproj", "<Project />")));

        var note = upload.Add(new UploadedFile("B.csproj", "<Project Sdk=\"Microsoft.NET.Sdk.Web\" />"));

        Assert.NotNull(note);
        Assert.Equal("B.csproj", upload.ProjectFile?.Name);
    }

    [Fact]
    public void Validate_WithoutCodeFiles_ReturnsError()
    {
        var upload = new ReviewUpload();
        upload.Add(new UploadedFile(".editorconfig", "root = true"));

        Assert.NotEmpty(upload.Validate());
    }

    [Fact]
    public void Validate_TotalLengthOverLimit_ReturnsError()
    {
        var upload = new ReviewUpload();
        for (var i = 0; i < 4; i++)
        {
            upload.Add(new UploadedFile($"File{i}.cs", new string('a', ReviewUpload.MaxCodeLength)));
        }

        Assert.Contains(upload.Validate(), e => e.Contains("上限"));
    }

    [Fact]
    public void ToRequest_IncludesSettingsAndDefaultTargetFramework()
    {
        var upload = new ReviewUpload();
        upload.Add(new UploadedFile("A.cs", "class A { }"));
        upload.Add(new UploadedFile("A.csproj", "<Project />"));
        upload.Add(new UploadedFile(".editorconfig", "root = true"));

        var request = upload.ToRequest(null);

        Assert.Equal(ReviewUpload.DefaultTargetFramework, request.TargetFramework);
        Assert.Equal("<Project />", request.ProjectFile);
        Assert.Equal("root = true", request.EditorConfig);
        Assert.Equal(new ReviewFileRequest("A.cs", "class A { }"), Assert.Single(request.Files));
        Assert.False(request.AdditionalFindings);
        Assert.True(upload.ToRequest("net10.0", additionalFindings: true).AdditionalFindings);
    }

    [Fact]
    public void Remove_SettingsFile_ClearsIt()
    {
        var upload = new ReviewUpload();
        upload.Add(new UploadedFile(".editorconfig", "root = true"));

        upload.Remove(upload.EditorConfig!);

        Assert.True(upload.IsEmpty);
    }
}
