using IntExt.Core;
using IntExt.Core.Disks;

namespace IntExt.App;

/// <summary>Una cartella (o "file in questa cartella") nell'analisi dello spazio.</summary>
public sealed class FolderRow(FolderEntryDto dto, long parentBytes) : LiveRow, ISearchable
{
    private FolderEntryDto _dto = dto;
    private long _parent = parentBytes;

    public static string KeyOf(FolderEntryDto d) => (d.IsFilesHere ? "*" : "") + d.Name.ToUpperInvariant();

    public FolderEntryDto Dto => _dto;
    public string Name => _dto.Label;
    public long Bytes => _dto.Bytes;
    public string SizeText => ByteFormat.Format(_dto.Bytes);
    public long Files => _dto.Files;
    public string FilesText => _dto.Files.ToString("N0");
    public double Share => _parent > 0 ? (double)_dto.Bytes / _parent : 0;
    public string ShareText => _parent > 0 ? $"{Share:P1}" : "";
    public bool CanOpen => !_dto.IsFilesHere && _dto.HasChildren;
    public string ToolTipText => _dto.IsFilesHere
        ? L.N("disk-rows.file-directly-in-this-folder", _dto.Files)
        : $"{_dto.Name}: {SizeText} in {L.N("common.files", _dto.Files)}";
    public string SearchText => _dto.Label;

    public void Update(FolderEntryDto dto, long parentBytes)
    {
        if (dto == _dto && parentBytes == _parent) return;
        _dto = dto;
        _parent = parentBytes;
        RaiseAll();
    }
}

public sealed class ExtensionRow(ExtensionDto dto) : LiveRow, ISearchable
{
    private ExtensionDto _dto = dto;
    public static string KeyOf(ExtensionDto d) => d.Extension.ToUpperInvariant();
    public string Extension => _dto.Label;
    public long Bytes => _dto.Bytes;
    public string SizeText => ByteFormat.Format(_dto.Bytes);
    public long Files => _dto.Files;
    public string FilesText => _dto.Files.ToString("N0");
    public string SearchText => _dto.Label;

    public void Update(ExtensionDto dto)
    {
        if (dto == _dto) return;
        _dto = dto;
        RaiseAll();
    }
}

public sealed class LargeFileRow(LargeFileDto dto) : LiveRow, ISearchable
{
    private LargeFileDto _dto = dto;
    public static string KeyOf(LargeFileDto d) => d.Path.ToUpperInvariant();
    public string Path => _dto.Path;
    public string Name => System.IO.Path.GetFileName(_dto.Path);
    public string Folder => System.IO.Path.GetDirectoryName(_dto.Path) ?? "";
    public long Bytes => _dto.Bytes;
    public string SizeText => ByteFormat.Format(_dto.Bytes);
    public DateTime Modified => _dto.LastWriteUtc;
    public string ModifiedText => _dto.LastWriteUtc == default ? "" : _dto.LastWriteUtc.ToLocalTime().ToString("dd/MM/yyyy");
    public string SearchText => _dto.Path;

    public void Update(LargeFileDto dto)
    {
        if (dto == _dto) return;
        _dto = dto;
        RaiseAll();
    }
}

/// <summary>Un attributo SMART nella tabella di dettaglio di un disco SATA.</summary>
public sealed class SmartAttributeRow(SmartAttributeDto dto)
{
    public SmartAttributeDto Dto => dto;
    public int Id => dto.Id;
    public string Name => dto.Name;
    public int Value => dto.Value;
    public int Worst => dto.Worst;
    public string ThresholdText => dto.Threshold > 0 ? dto.Threshold.ToString() : "–";
    public long Raw => dto.Raw;
    public string RawText => dto.Raw.ToString("N0");
    public bool Flag => dto.Failing || (dto.Important && dto.Raw > 0 && dto.Id is 5 or 196 or 197 or 198 or 187);
    public string ToolTipText => dto.Failing
        ? L.T("disk-rows.below-manufacturers-threshold-disk-expects-to", dto.Threshold)
        : dto.Important ? L.T("disk-rows.attribute-that-matters-for-disks-health") : L.T("disk-rows.normalised-value-higher-is-better");
}

/// <summary>File più grande di una categoria nell'anteprima della pulizia.</summary>
public sealed class CleanupFileRow(LargeFileDto dto, string category)
{
    public string Category => category;
    public string Path => dto.Path;
    public long Bytes => dto.Bytes;
    public string SizeText => ByteFormat.Format(dto.Bytes);
    public string ModifiedText => dto.LastWriteUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
}
