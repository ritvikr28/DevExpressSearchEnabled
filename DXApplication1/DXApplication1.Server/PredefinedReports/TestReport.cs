using DevExpress.XtraReports.Parameters;

namespace DXApplication1.PredefinedReports
{
    public partial class TestReport : DevExpress.XtraReports.UI.XtraReport
    {
        public TestReport()
        {
            InitializeComponent();
            Parameters.Add(new Parameter
            {
                Name = "userId",
                Description = "User ID",
                Type = typeof(string),
                Visible = true
            });
        }
    }
}
