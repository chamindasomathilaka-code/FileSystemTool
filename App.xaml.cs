using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace FileSystemTool;

public partial class App : Application
{
	private static readonly string LogPath = Path.Combine(AppContext.BaseDirectory, "startup.log");

	public void App_Startup(object? sender, StartupEventArgs e)
	{
		AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
		DispatcherUnhandledException += App_DispatcherUnhandledException;
		TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;

		try
		{
			// Create and show main window ourselves so the Startup handler is in place
			var wnd = new MainWindow();
			wnd.Show();
		}
		catch (Exception ex)
		{
			LogException("App_Startup exception", ex);
			MessageBox.Show($"Startup error: {ex.Message}\nSee startup.log", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
			Environment.Exit(1);
		}
	}

	private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
	{
		LogException("DispatcherUnhandledException", e.Exception);
		MessageBox.Show($"Unhandled UI exception: {e.Exception.Message}\nSee startup.log", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
		e.Handled = true;
		Environment.Exit(1);
	}

	private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
	{
		if (e.ExceptionObject is Exception ex)
		{
			LogException("CurrentDomain UnhandledException", ex);
			MessageBox.Show($"Unhandled exception: {ex.Message}\nSee startup.log", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
		}
		Environment.Exit(1);
	}

	// SEV-5 FIX: Correct nullable sender type to match EventHandler<T> delegate signature.
	private void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
	{
		LogException("UnobservedTaskException", e.Exception);
		e.SetObserved();
	}

	private static void LogException(string title, Exception ex)
	{
		try
		{
			File.AppendAllText(LogPath, $"[{DateTime.Now:O}] {title}: {ex}\n");
		}
		catch { }
	}
}
