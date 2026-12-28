import * as ImagePicker from 'expo-image-picker'
import * as ImageManipulator from 'expo-image-manipulator'

/** Takes a proof-of-delivery photo and compresses it (this also drops EXIF/GPS). Returns null if cancelled. */
export async function takeProofPhoto(): Promise<string | null> {
  const p = await ImagePicker.requestCameraPermissionsAsync()
  if (!p.granted) throw new Error('Camera permission is needed to take a photo. You can enable it in Settings.')
  const result = await ImagePicker.launchCameraAsync({ mediaTypes: ['images'], quality: 0.8, exif: false })
  if (result.canceled || !result.assets[0]) return null
  const out = await ImageManipulator.manipulateAsync(result.assets[0].uri, [{ resize: { width: 1600 } }], { compress: 0.7, format: ImageManipulator.SaveFormat.JPEG })
  return out.uri
}
