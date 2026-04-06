import DxReportDesigner, { Callbacks, DesignerModelSettings, PreviewSettings, RequestOptions } from "devexpress-reporting-react/dx-report-designer";
import { SearchSettings } from 'devexpress-reporting-react/dx-report-viewer';
import './ReportDesigner.css';

export default function ReportDesigner(props: { hostUrl: string }) {
    const getDesignerModelAction = 'DXXRD/GetDesignerModel';
    const getLocalizationAction = 'DXXRD/GetLocalization';
    const reportUrl = 'Report1';

    return (
        <DxReportDesigner reportUrl={reportUrl} height="calc(100vh - 90px)" developmentMode={true}>
            <RequestOptions host={props.hostUrl} getLocalizationAction={getLocalizationAction} getDesignerModelAction={getDesignerModelAction} />
            <Callbacks BeforeRender={() => {}} />
            <DesignerModelSettings>
                <PreviewSettings>
                    <SearchSettings searchEnabled={true} />
                </PreviewSettings>
            </DesignerModelSettings>
        </DxReportDesigner>
    );
}
