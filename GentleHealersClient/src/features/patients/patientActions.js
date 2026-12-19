import { FilePlus2, FileText, Send } from 'lucide-vue-next'

const viewDossier = { key: 'dossier', icon: FileText, route: 'patient-record' }
const refer = { key: 'refer', icon: Send, route: 'patient-referral' }
const viewAppointments = { key: 'appointments', icon: FileText, route: 'admin-patient-appointments' }
const addRecordData = { key: 'addRecord', icon: FilePlus2, route: 'patient-record-add' }

export const patientActionsByRole = {
  GeneralPractitioner: [refer, viewDossier],
  AdministrativeStaff: [viewAppointments],
  Specialist: [viewDossier],
  Nurse: [addRecordData],
}
