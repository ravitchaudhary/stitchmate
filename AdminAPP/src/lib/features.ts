import { useQuery } from '@tanstack/react-query'
import { get } from './api'

export interface Features { companyFabric: boolean }

/** Optional facilities the business has switched on (Settings). Treated as off until the answer arrives. */
export function useFeatures() {
  return useQuery({ queryKey: ['features'], queryFn: () => get<Features>('/features'), staleTime: 15_000, refetchInterval: 30_000 })
}
