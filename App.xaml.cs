using System.Threading;
using System.Windows;

namespace DynamicIsland;

public partial class App : System.Windows.Application
{
    public const string SingleInstanceMutexName = "Global\\WindowsDynamicIsland_SingleInstance_Mutex";
    private Mutex? _instanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            // 已有灵动岛实例运行，防止重复打开
            Shutdown(0);
            return;
        }

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _instanceMutex?.ReleaseMutex();
            _instanceMutex?.Dispose();
        }
        catch
        {
            // ignore
        }
        base.OnExit(e);
    }
}
