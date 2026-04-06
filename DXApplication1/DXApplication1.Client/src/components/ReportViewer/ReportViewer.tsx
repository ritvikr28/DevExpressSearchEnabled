import { useState } from 'react';
import DxReportViewer, { ProgressBarSettings, RequestOptions } from 'devexpress-reporting-react/dx-report-viewer';
import './ReportViewer.css';

export default function ReportViewer(props: { hostUrl: string }) {
    const [userId, setUserId] = useState('');
    const [activeToken, setActiveToken] = useState('');
    const [error, setError] = useState('');
    const invokeAction = '/DXXRDV';
    const getLocalizationAction = `${invokeAction}/GetLocalization`;

    // Encodes any string IDs (integers, GUIDs, etc.) as base64url.
    // Uses pipe delimiter — safe for both integers and GUIDs.
    // Stateless: any k8s pod can decode without shared state.
    const encodeIds = (ids: string[]): string => {
        const bytes = new TextEncoder().encode(ids.join('|'));
        let binary = '';
        for (let i = 0; i < bytes.length; i++) binary += String.fromCharCode(bytes[i]);
        return 'b64_' + btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=/g, '');
    };

    const submit = () => {
        const trimmed = userId.trim();
        if (!trimmed) return;
        const ids = trimmed
            .split(',')
            .map(x => x.trim().replace(/^["'\s]+|["'\s]+$/g, ''))  // strip surrounding quotes (pasted from JSON arrays etc.)
            .filter(x => x.length > 0);
        if (ids.length === 0) { setError('Enter at least one ID'); return; }
        setError('');
        setActiveToken(encodeIds(ids));
    };

    return (
        <div>
            <div style={{
                display: 'flex', alignItems: 'center', gap: 10,
                padding: '8px 16px', background: '#f8f9fa',
                borderBottom: '2px solid #0d6efd'
            }}>
                <label style={{ fontWeight: 600, fontSize: 13 }}>User ID</label>
                <input
                    type="text"
                    value={userId}
                    autoFocus
                    onChange={e => setUserId(e.target.value)}
                    onKeyDown={e => { e.stopPropagation(); if (e.key === 'Enter') submit(); }}
                    onKeyUp={e => e.stopPropagation()}
                    placeholder="e.g. guid1, guid2, guid3"
                    style={{
                        padding: '5px 10px', border: '1px solid #ced4da',
                        borderRadius: 4, fontSize: 13, height: 38, width: 1000
                    }}
                />
                <button onClick={submit} style={{
                    padding: '5px 20px', backgroundColor: '#0d6efd', color: '#fff',
                    border: 'none', borderRadius: 4, fontSize: 13, height: 32, cursor: 'pointer'
                }}>
                    Generate
                </button>
            </div>

            {error && <div style={{ color: 'red', padding: '4px 16px', fontSize: 12 }}>{error}</div>}

            {activeToken && (
                <DxReportViewer
                    key={activeToken}
                    reportUrl={`Report1__${activeToken}`}
                    height="calc(100vh - 90px)"
                    developmentMode={true}
                >
                    <RequestOptions invokeAction={invokeAction} getLocalizationAction={getLocalizationAction} host={props.hostUrl} />
                    <ProgressBarSettings position="BottomLeft" />
                </DxReportViewer>
            )}
        </div>
    );
}

