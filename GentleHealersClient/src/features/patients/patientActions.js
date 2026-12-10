import { FileText, FilePlus, Send } from 'lucide-vue-next'

const viewDossier = { key: 'dossier', icon: FileText, route: 'patient-record' }
const addToDossier = { key: 'add', icon: FilePlus, route: 'patient-dossier-add' }
const refer = { key: 'refer', icon: Send, route: 'patient-referral' }
const viewAppointments = { key: 'appointments', icon: FileText, route: 'admin-patient-appointments' }

// For when the pages get implemented
// GeneralPractitioner: [refer, viewDossier, addToDossier],
//   Nurse: [addToDossier],
export const patientActionsByRole = {
  GeneralPractitioner: [refer, viewDossier],
  AdministrativeStaff: [viewAppointments],
  Specialist: [viewDossier],
  Nurse: [viewDossier],
}