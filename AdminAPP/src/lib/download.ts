import toast from 'react-hot-toast'
import { api, errorMessage } from './api'

/** Downloads a file from an authenticated endpoint (a plain link cannot send the access token). */
export async function download(url: string, params?: object) {
  try {
    const r = await api.get<Blob>(url, { params, responseType: 'blob' })
    const name = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(r.headers['content-disposition'] ?? '')?.[1] ?? 'download'
    const href = URL.createObjectURL(r.data)
    const a = document.createElement('a')
    a.href = href; a.download = decodeURIComponent(name); document.body.appendChild(a); a.click(); a.remove()
    setTimeout(() => URL.revokeObjectURL(href), 1000)
  } catch (e) {
    const data = (e as { response?: { data?: unknown } }).response?.data
    if (data instanceof Blob) { try { toast.error(JSON.parse(await data.text()).title ?? 'Download failed.'); return } catch { /* fall through */ } }
    toast.error(errorMessage(e))
  }
}
