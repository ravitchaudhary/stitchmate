import { useMutation, useQueryClient } from '@tanstack/react-query'
import toast from 'react-hot-toast'
import { errorMessage } from './api'

/** Mutation helper: toast on success/failure and invalidate query keys. */
export function useAction<TArgs = void, TRes = unknown>(fn: (a: TArgs) => Promise<TRes>, opts?: { success?: string; invalidate?: (string | undefined)[][]; onDone?: (r: TRes) => void }) {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: fn,
    onSuccess: r => {
      if (opts?.success) toast.success(opts.success)
      opts?.invalidate?.forEach(k => qc.invalidateQueries({ queryKey: k }))
      opts?.onDone?.(r)
    },
    onError: e => toast.error(errorMessage(e)),
  })
}
