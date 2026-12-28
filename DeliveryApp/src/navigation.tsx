import { createNativeStackNavigator } from '@react-navigation/native-stack'
import { createBottomTabNavigator } from '@react-navigation/bottom-tabs'
import { Ionicons } from '@expo/vector-icons'
import { useSafeAreaInsets } from 'react-native-safe-area-context'
import { colors } from './lib/theme'
import DeliveriesScreen from './screens/DeliveriesScreen'
import DeliveryScreen from './screens/DeliveryScreen'
import ProfileScreen from './screens/ProfileScreen'

export type RootParams = { Tabs: undefined; Delivery: { id: string } }
type TabParams = { ToDeliver: undefined; History: undefined; Profile: undefined }

const Stack = createNativeStackNavigator<RootParams>()
const Tab = createBottomTabNavigator<TabParams>()

const OpenTab = () => <DeliveriesScreen history={false} />
const HistoryTab = () => <DeliveriesScreen history />

function Tabs() {
  // Android draws the app behind the system navigation buttons, so the tab bar has to sit above them.
  const { bottom } = useSafeAreaInsets()
  return (
    <Tab.Navigator screenOptions={({ route }) => ({
      headerShown: false, tabBarActiveTintColor: colors.brand, tabBarInactiveTintColor: colors.faint,
      tabBarStyle: { height: 62 + bottom, paddingTop: 6, paddingBottom: 8 + bottom, borderTopColor: colors.border }, tabBarLabelStyle: { fontSize: 11, fontWeight: '600' },
      tabBarIcon: ({ color, focused }) => <Ionicons color={color} size={23} name={({ ToDeliver: focused ? 'cube' : 'cube-outline', History: focused ? 'time' : 'time-outline', Profile: focused ? 'person' : 'person-outline' } as const)[route.name]} />,
    })}>
      <Tab.Screen name="ToDeliver" component={OpenTab} options={{ tabBarLabel: 'To deliver' }} />
      <Tab.Screen name="History" component={HistoryTab} />
      <Tab.Screen name="Profile" component={ProfileScreen} />
    </Tab.Navigator>
  )
}

export default function Navigation() {
  return (
    <Stack.Navigator screenOptions={{ headerShown: false }}>
      <Stack.Screen name="Tabs" component={Tabs} />
      <Stack.Screen name="Delivery" component={DeliveryScreen} />
    </Stack.Navigator>
  )
}
