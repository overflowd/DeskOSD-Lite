using DeskOSD.Lite.Core.Models;

namespace DeskOSD.Lite.Core.Services;

public interface ISettingsStore
{
    LiteSettings Load();
    void Save(LiteSettings settings);
}
