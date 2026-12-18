using System;
using System.IO;
using System.Windows.Forms;

namespace InstallTo;

internal static class Program
{
    private const string Title = "InstallTo";

    [STAThread]
    private static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        try
        {
            if (args.Length == 0)
                return OfferRegistration();

            switch (args[0])
            {
                case "--register":
                    Registration.Register();
                    return 0;
                case "--unregister":
                    Registration.Unregister();
                    return 0;
            }

            string apk = Path.GetFullPath(args[0]);
            if (!File.Exists(apk))
            {
                MessageBox.Show($"File not found:\n{apk}", Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 2;
            }

            using var form = new InstallForm(apk);
            Application.Run(form);
            return form.LastInstallSucceeded ? 0 : 1;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    /// <summary>Started without a file: offer to add or remove the Open with entry.</summary>
    private static int OfferRegistration()
    {
        if (Registration.IsRegisteredHere())
        {
            var remove = MessageBox.Show(
                "InstallTo is in the Open with menu for .apk files.\n\nDo you want to remove it?",
                Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (remove == DialogResult.Yes)
                Registration.Unregister();
            return 0;
        }

        var add = MessageBox.Show(
            "Add InstallTo to the Open with menu for .apk files?\n\n" +
            $"Windows will start it from its current location:\n{Application.ExecutablePath}",
            Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (add == DialogResult.Yes)
        {
            Registration.Register();
            MessageBox.Show(
                "Done. Right-click an .apk file and choose Open with > InstallTo (ADB).\n\n" +
                "To make it the default, pick \"Choose another app\" there and tick \"Always use this app\".",
                Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        return 0;
    }
}
