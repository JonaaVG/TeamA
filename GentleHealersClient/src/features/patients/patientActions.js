import { FileText, FilePlus, Send } from 'lucide-vue-next'

const viewDossier = { key: 'dossier', icon: FileText, route: 'patient-dossier' }
const addToDossier = { key: 'add', icon: FilePlus, route: 'patient-dossier-add' }
const refer = { key: 'refer', icon: Send, route: 'patient-referral' }
const viewAppointments = { key: 'appointments', icon: Calendar, route: 'admin-patient-appointments' }
// For when the pages get implemented
// GeneralPractitioner: [refer, viewDossier, addToDossier],
//   Nurse: [addToDossier],
export const patientActionsByRole = {
  GeneralPractitioner: [refer],
  AdministrativeStaff: [viewAppointments],
//   Specialist: [viewDossier, addToDossier],
}