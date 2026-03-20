using System;
using System.IO;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using DesignAutomationFramework;

namespace LinkDxfPlugin
{
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class LinkDxfApp : IExternalDBApplication
    {
        public ExternalDBApplicationResult OnStartup(ControlledApplication application)
        {
            DesignAutomationBridge.DesignAutomationReadyEvent += HandleDesignAutomationReadyEvent;
            return ExternalDBApplicationResult.Succeeded;
        }

        public ExternalDBApplicationResult OnShutdown(ControlledApplication application)
        {
            return ExternalDBApplicationResult.Succeeded;
        }

        public void HandleDesignAutomationReadyEvent(object sender, DesignAutomationReadyEventArgs e)
        {
            e.Succeeded = LinkDxf(e.DesignAutomationData);
        }

        private bool LinkDxf(DesignAutomationData data)
        {
            if (data == null) return false;

            Application app = data.RevitApp;
            string modelPath = data.FilePath;
            if (string.IsNullOrEmpty(modelPath)) return false;

            Document doc = data.RevitDoc;
            if (doc == null) return false;

            using (Transaction trans = new Transaction(doc, "Link DXF"))
            {
                trans.Start();

                try
                {
                    // The DXF file will be provided as an input named 'dxfInput'
                    string dxfPath = Path.Combine(Directory.GetCurrentDirectory(), "dxfInput.dxf");

                    if (!File.Exists(dxfPath))
                    {
                        Console.WriteLine("DXF input file not found at " + dxfPath);
                        return false;
                    }

                    DWGImportOptions options = new DWGImportOptions();
                    options.Placement = ImportPlacement.Origin;
                    options.ThisViewOnly = false; // Import as model element, visible in all views
                    
                    ElementId linkId = ElementId.InvalidElementId;
                    bool result = doc.Import(dxfPath, options, null, out linkId);

                    Console.WriteLine($"[DXF IMPORT] Import result: {result}, LinkId: {linkId}");

                    if (result && linkId != ElementId.InvalidElementId)
                    {
                        Console.WriteLine("[DXF IMPORT] Successfully imported DXF: " + dxfPath);
                        Console.WriteLine("[DXF IMPORT] DXF imported as element ID: " + linkId);
                        Console.WriteLine("[DXF IMPORT] Skipping ModelLine conversion for now - keeping original import");
                    }
                    else
                    {
                        Console.WriteLine("[DXF IMPORT ERROR] Failed to import DXF.");
                        return false;
                    }

                    trans.Commit();
                    Console.WriteLine("[DXF IMPORT] Transaction committed successfully");
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Error during DXF linking: " + ex.Message);
                    trans.RollBack();
                    return false;
                }
            }

            // Save the document (Design Automation will handle returning the output file)
            ModelPath path = ModelPathUtils.ConvertUserVisiblePathToModelPath("result.rvt");
            doc.SaveAs(path, new SaveAsOptions());

            return true;
        }
    }
}
