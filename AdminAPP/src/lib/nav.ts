import { LayoutDashboard, ShoppingBag, CalendarCheck, Ruler, Shirt, Boxes, Calculator, Users, UserCog, ScrollText, MapPin, Factory, Bell, BarChart3, Settings as SettingsIcon, MessageSquareText, ShieldCheck, TrendingUp, Truck, Layers, Globe2, Megaphone, type LucideIcon } from 'lucide-react'

export interface NavItem { to: string; label: string; icon: LucideIcon; /** Shown only while this facility is switched on. */ feature?: 'companyFabric'; /** Any of these permissions opens the page; empty means everyone signed in. */ perm: string[] }

const REPORTS = ['reports.view', 'reports.finance', 'reports.production', 'reports.inventory']

export const nav: { group: string; items: NavItem[] }[] = [
  { group: 'Operations', items: [
    { to: '/notifications', label: 'Notifications', icon: Bell, perm: [] },
    { to: '/', label: 'Dashboard', icon: LayoutDashboard, perm: ['dashboard.view'] },
    { to: '/analytics', label: 'Analytics', icon: TrendingUp, perm: ['analytics.view'] },
    { to: '/reports', label: 'Reports', icon: BarChart3, perm: REPORTS },
    { to: '/orders', label: 'Orders', icon: ShoppingBag, perm: ['orders.view'] },
    { to: '/visits', label: 'Field Visits', icon: CalendarCheck, perm: ['visits.view'] },
    { to: '/production', label: 'Production', icon: Factory, perm: ['production.view', 'quality.inspect'] },
    { to: '/deliveries', label: 'Deliveries', icon: Truck, perm: ['deliveries.view'] },
  ] },
  { group: 'Catalogue & Rules', items: [
    { to: '/categories', label: 'Categories', icon: Layers, perm: ['catalog.view'] },
    { to: '/garments', label: 'Garments', icon: Shirt, perm: ['catalog.view'] },
    { to: '/measurements', label: 'Measurement Master', icon: Ruler, perm: ['catalog.view'] },
    { to: '/fabrics', label: 'Fabrics & Stock', icon: Boxes, perm: ['fabric.view'], feature: 'companyFabric' },
    { to: '/rules', label: 'Consumption Rules', icon: Calculator, perm: ['rules.view'] },
  ] },
  { group: 'Administration', items: [
    { to: '/customers', label: 'Customers', icon: Users, perm: ['customers.view'] },
    { to: '/staff', label: 'Staff', icon: UserCog, perm: ['staff.manage'] },
    { to: '/roles', label: 'Roles & permissions', icon: ShieldCheck, perm: ['roles.manage'] },
    { to: '/locations', label: 'Locations', icon: Globe2, perm: ['areas.manage'] },
    { to: '/areas', label: 'Service Areas', icon: MapPin, perm: ['areas.manage'] },
    { to: '/banners', label: 'Banners', icon: Megaphone, perm: ['banners.manage'] },
    { to: '/audit', label: 'Audit Log', icon: ScrollText, perm: ['audit.view'] },
    { to: '/settings', label: 'Settings', icon: SettingsIcon, perm: ['settings.manage'] },
    { to: '/notification-templates', label: 'Notification templates', icon: MessageSquareText, perm: ['templates.manage'] },
  ] },
]

/** Where to land when the requested page is not allowed: the first page this person may open. */
export const firstAllowed = (has: (...p: string[]) => boolean) => nav.flatMap(g => g.items).find(i => i.perm.length > 0 && has(...i.perm))?.to ?? '/notifications'
