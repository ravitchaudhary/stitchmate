import { Navigate, Route, Routes } from 'react-router-dom'
import { useAuth } from './lib/auth'
import Layout from './components/Layout'
import Login from './pages/Login'
import Dashboard from './pages/Dashboard'
import Orders from './pages/Orders'
import OrderDetail from './pages/OrderDetail'
import Visits from './pages/Visits'
import Production from './pages/Production'
import Garments from './pages/Garments'
import Categories from './pages/Categories'
import Locations from './pages/Locations'
import Banners from './pages/Banners'
import MeasurementMaster from './pages/MeasurementMaster'
import Fabrics from './pages/Fabrics'
import Rules from './pages/Rules'
import Customers from './pages/Customers'
import CustomerDetail from './pages/CustomerDetail'
import Staff from './pages/Staff'
import ServiceAreas from './pages/ServiceAreas'
import Audit from './pages/Audit'
import Notifications from './pages/Notifications'
import Reports from './pages/Reports'
import Settings from './pages/Settings'
import NotificationTemplates from './pages/NotificationTemplates'
import Roles from './pages/Roles'
import Analytics from './pages/Analytics'
import Deliveries from './pages/Deliveries'
import { firstAllowed } from './lib/nav'
import { useFeatures } from './lib/features'
import { Loading } from './components/ui'

function Protected({ perm, children }: { perm?: string[]; children: React.ReactNode }) {
  const { user, permissions, has } = useAuth()
  if (!user) return <Navigate to="/login" replace />
  if (permissions === null) return <Loading />
  if (perm && !has(...perm)) return <Navigate to={firstAllowed(has)} replace />
  return <>{children}</>
}

function CompanyFabric({ children }: { children: React.ReactNode }) {
  const { data, isLoading } = useFeatures()
  if (isLoading) return <Loading />
  return data?.companyFabric ? <>{children}</> : <Navigate to="/" replace />
}

const REPORTS = ['reports.view', 'reports.finance', 'reports.production', 'reports.inventory']

export default function App() {
  const { has } = useAuth()
  const home = has('dashboard.view') ? <Dashboard /> : <Navigate to={firstAllowed(has)} replace />
  return (
    <Routes>
      <Route path="/login" element={<Login />} />
      <Route element={<Protected><Layout /></Protected>}>
        <Route index element={home} />
        <Route path="notifications" element={<Notifications />} />
        <Route path="analytics" element={<Protected perm={['analytics.view']}><Analytics /></Protected>} />
        <Route path="deliveries" element={<Protected perm={['deliveries.view']}><Deliveries /></Protected>} />
        <Route path="reports" element={<Protected perm={REPORTS}><Reports /></Protected>} />
        <Route path="reports/:key" element={<Protected perm={REPORTS}><Reports /></Protected>} />
        <Route path="orders" element={<Protected perm={['orders.view']}><Orders /></Protected>} />
        <Route path="orders/:id" element={<Protected perm={['orders.view']}><OrderDetail /></Protected>} />
        <Route path="visits" element={<Protected perm={['visits.view']}><Visits /></Protected>} />
        <Route path="production" element={<Protected perm={['production.view', 'quality.inspect']}><Production /></Protected>} />
        <Route path="banners" element={<Protected perm={['banners.manage']}><Banners /></Protected>} />
        <Route path="locations" element={<Protected perm={['areas.manage']}><Locations /></Protected>} />
        <Route path="categories" element={<Protected perm={['catalog.view']}><Categories /></Protected>} />
        <Route path="garments" element={<Protected perm={['catalog.view']}><Garments /></Protected>} />
        <Route path="measurements" element={<Protected perm={['catalog.view']}><MeasurementMaster /></Protected>} />
        <Route path="fabrics" element={<Protected perm={['fabric.view']}><CompanyFabric><Fabrics /></CompanyFabric></Protected>} />
        <Route path="rules" element={<Protected perm={['rules.view']}><Rules /></Protected>} />
        <Route path="customers" element={<Protected perm={['customers.view']}><Customers /></Protected>} />
        <Route path="customers/:id" element={<Protected perm={['customers.view']}><CustomerDetail /></Protected>} />
        <Route path="staff" element={<Protected perm={['staff.manage']}><Staff /></Protected>} />
        <Route path="roles" element={<Protected perm={['roles.manage']}><Roles /></Protected>} />
        <Route path="areas" element={<Protected perm={['areas.manage']}><ServiceAreas /></Protected>} />
        <Route path="audit" element={<Protected perm={['audit.view']}><Audit /></Protected>} />
        <Route path="settings" element={<Protected perm={['settings.manage']}><Settings /></Protected>} />
        <Route path="notification-templates" element={<Protected perm={['templates.manage']}><NotificationTemplates /></Protected>} />
      </Route>
      <Route path="*" element={<Navigate to="/" replace />} />
    </Routes>
  )
}
