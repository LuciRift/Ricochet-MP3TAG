using Ricochet.Mp3Tag.Core.Model;
using Ricochet.Mp3Tag.Core.Scripting;
using Ricochet.Mp3Tag.Services;

namespace Ricochet.Mp3Tag.ViewModels;

/// <summary>One line of the file list: a file and its cells' text.</summary>
public sealed class FileRow : Observable
{
    private string[] _cells = [];

    public FileRow(AudioFile file) => File = file;

    public AudioFile File { get; }

    public string[] Cells
    {
        get => _cells;
        private set => Set(ref _cells, value);
    }

    public bool HasError => File.Error is not null;

    /// <summary>Recomputes every cell from the file's current tag.</summary>
    public void Refresh(IReadOnlyList<ColumnDef> columns, int index)
    {
        var context = new ScriptContext(File) { Counter = index + 1 };
        var cells = new string[columns.Count];
        for (var i = 0; i < columns.Count; i++)
        {
            try
            {
                cells[i] = Script.Run(columns[i].Value, context).Replace("\r", " ").Replace('\n', ' ');
            }
            catch (Exception)
            {
                cells[i] = string.Empty;
            }
        }
        Cells = cells;
        Raise(nameof(HasError));
    }
}
