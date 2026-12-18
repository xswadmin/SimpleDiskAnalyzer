namespace SimpleDiskAnalyzer.Core.Analysis;

public enum FileCategory
{
    Folder,
    Video,
    Audio,
    Image,
    Archive,
    Code,
    Executable,
    Document,
    DiskImage,
    SystemAndData,
    Other
}

public static class FileCategoryClassifier
{
    private static readonly Dictionary<string, FileCategory> ExtensionMap = new(StringComparer.OrdinalIgnoreCase)
    {
        // Video
        [".mp4"] = FileCategory.Video,
        [".mkv"] = FileCategory.Video,
        [".avi"] = FileCategory.Video,
        [".mov"] = FileCategory.Video,
        [".wmv"] = FileCategory.Video,
        [".flv"] = FileCategory.Video,
        [".webm"] = FileCategory.Video,
        [".m4v"] = FileCategory.Video,
        [".mpg"] = FileCategory.Video,
        [".mpeg"] = FileCategory.Video,
        [".ts"] = FileCategory.Video,
        [".m2ts"] = FileCategory.Video,

        // Audio
        [".mp3"] = FileCategory.Audio,
        [".flac"] = FileCategory.Audio,
        [".wav"] = FileCategory.Audio,
        [".ogg"] = FileCategory.Audio,
        [".aac"] = FileCategory.Audio,
        [".m4a"] = FileCategory.Audio,
        [".wma"] = FileCategory.Audio,
        [".opus"] = FileCategory.Audio,
        [".aiff"] = FileCategory.Audio,

        // Image
        [".jpg"] = FileCategory.Image,
        [".jpeg"] = FileCategory.Image,
        [".png"] = FileCategory.Image,
        [".gif"] = FileCategory.Image,
        [".webp"] = FileCategory.Image,
        [".bmp"] = FileCategory.Image,
        [".svg"] = FileCategory.Image,
        [".ico"] = FileCategory.Image,
        [".tif"] = FileCategory.Image,
        [".tiff"] = FileCategory.Image,
        [".psd"] = FileCategory.Image,
        [".raw"] = FileCategory.Image,
        [".heic"] = FileCategory.Image,
        [".avif"] = FileCategory.Image,

        // Archive
        [".zip"] = FileCategory.Archive,
        [".7z"] = FileCategory.Archive,
        [".rar"] = FileCategory.Archive,
        [".tar"] = FileCategory.Archive,
        [".gz"] = FileCategory.Archive,
        [".bz2"] = FileCategory.Archive,
        [".xz"] = FileCategory.Archive,
        [".zst"] = FileCategory.Archive,
        [".cab"] = FileCategory.Archive,
        [".nupkg"] = FileCategory.Archive,

        // Code
        [".cs"] = FileCategory.Code,
        [".cpp"] = FileCategory.Code,
        [".cc"] = FileCategory.Code,
        [".c"] = FileCategory.Code,
        [".h"] = FileCategory.Code,
        [".hpp"] = FileCategory.Code,
        [".py"] = FileCategory.Code,
        [".rs"] = FileCategory.Code,
        [".java"] = FileCategory.Code,
        [".js"] = FileCategory.Code,
        [".jsx"] = FileCategory.Code,
        [".tsx"] = FileCategory.Code,
        [".json"] = FileCategory.Code,
        [".xml"] = FileCategory.Code,
        [".yaml"] = FileCategory.Code,
        [".yml"] = FileCategory.Code,
        [".toml"] = FileCategory.Code,
        [".md"] = FileCategory.Code,
        [".html"] = FileCategory.Code,
        [".htm"] = FileCategory.Code,
        [".css"] = FileCategory.Code,
        [".scss"] = FileCategory.Code,
        [".xaml"] = FileCategory.Code,
        [".csproj"] = FileCategory.Code,
        [".sln"] = FileCategory.Code,
        [".sql"] = FileCategory.Code,
        [".ps1"] = FileCategory.Code,
        [".sh"] = FileCategory.Code,
        [".bat"] = FileCategory.Code,
        [".cmd"] = FileCategory.Code,
        [".go"] = FileCategory.Code,

        // Executable
        [".exe"] = FileCategory.Executable,
        [".dll"] = FileCategory.Executable,
        [".msi"] = FileCategory.Executable,
        [".msix"] = FileCategory.Executable,
        [".sys"] = FileCategory.Executable,
        [".so"] = FileCategory.Executable,
        [".dylib"] = FileCategory.Executable,
        [".apk"] = FileCategory.Executable,
        [".jar"] = FileCategory.Executable,
        [".pdb"] = FileCategory.Executable,
        [".lib"] = FileCategory.Executable,
        [".obj"] = FileCategory.Executable,

        // Document
        [".pdf"] = FileCategory.Document,
        [".doc"] = FileCategory.Document,
        [".docx"] = FileCategory.Document,
        [".xls"] = FileCategory.Document,
        [".xlsx"] = FileCategory.Document,
        [".ppt"] = FileCategory.Document,
        [".pptx"] = FileCategory.Document,
        [".txt"] = FileCategory.Document,
        [".csv"] = FileCategory.Document,
        [".rtf"] = FileCategory.Document,
        [".odt"] = FileCategory.Document,
        [".epub"] = FileCategory.Document,

        // DiskImage
        [".iso"] = FileCategory.DiskImage,
        [".img"] = FileCategory.DiskImage,
        [".vhd"] = FileCategory.DiskImage,
        [".vhdx"] = FileCategory.DiskImage,
        [".vmdk"] = FileCategory.DiskImage,
        [".vdi"] = FileCategory.DiskImage,
        [".dmg"] = FileCategory.DiskImage,
        [".wim"] = FileCategory.DiskImage,
        [".esd"] = FileCategory.DiskImage,

        // SystemAndData
        [".db"] = FileCategory.SystemAndData,
        [".sqlite"] = FileCategory.SystemAndData,
        [".sqlite3"] = FileCategory.SystemAndData,
        [".mdf"] = FileCategory.SystemAndData,
        [".ldf"] = FileCategory.SystemAndData,
        [".log"] = FileCategory.SystemAndData,
        [".bak"] = FileCategory.SystemAndData,
        [".tmp"] = FileCategory.SystemAndData,
        [".bin"] = FileCategory.SystemAndData,
        [".dat"] = FileCategory.SystemAndData,
        [".dmp"] = FileCategory.SystemAndData,
        [".pak"] = FileCategory.SystemAndData,
        [".evtx"] = FileCategory.SystemAndData
    };

    public static FileCategory Classify(string? extension, bool isDirectory = false)
    {
        if (isDirectory)
        {
            return FileCategory.Folder;
        }

        if (string.IsNullOrWhiteSpace(extension))
        {
            return FileCategory.Other;
        }

        return ExtensionMap.TryGetValue(extension, out FileCategory category)
            ? category
            : FileCategory.Other;
    }

    public static string GetDisplayName(FileCategory category) => category switch
    {
        FileCategory.Folder => "Folders",
        FileCategory.Video => "Video",
        FileCategory.Audio => "Audio",
        FileCategory.Image => "Images",
        FileCategory.Archive => "Archives",
        FileCategory.Code => "Code & Config",
        FileCategory.Executable => "Executables & Binaries",
        FileCategory.Document => "Documents",
        FileCategory.DiskImage => "Disk Images",
        FileCategory.SystemAndData => "System & Data",
        _ => "Other"
    };
}
