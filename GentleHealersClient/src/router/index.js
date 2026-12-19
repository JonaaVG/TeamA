import { createRouter, createWebHistory } from 'vue-router'
import { canImportTreatmentCodes, getTreatmentCodeClaims } from '@/features/treatmentCodes/access'
import DashboardPage from '@/views/DashboardPage.vue'
import { parseJwt } from '@/services/JwtParser.js'
import api from '@/services/api'

// Define the routes array first
const routes = [
  {
    path: '/beheer/zorgbehandelingen/importeren',
    name: 'treatment-code-import',
    component: () => import('../views/TreatmentCodeImportPage.vue'),
    meta: {
      auth: true,
    },
    beforeEnter: () => {
      const token = localStorage.getItem('token')
      if (!getTreatmentCodeClaims(token)) {
        localStorage.removeItem('token')
        localStorage.removeItem('userRole')
        return { name: 'login' }
      }
      if (!canImportTreatmentCodes(token)) return { name: 'dashboard' }
      return true
    },
  },
  {
    path: '/admin/treatment-codes/import',
    redirect: { name: 'treatment-code-import' },
  },
  {
    path: '/',
    name: 'dashboard',
    component: DashboardPage,
    meta: {
      auth: true,
    }
  },
  {
    path: '/login',
    name: 'login',
    component: () => import('../views/LoginPage.vue'),
    meta: {
      auth: false,
    }
  },
  {
    path: '/activeer',
    name: 'setuppassword',
    component: () => import('../views/Patient/SetUpPasswordPage.vue'),
    meta: {
      auth: false,
    }
  },
  {
    path: '/patient/aanmaken',
    name: 'addpatient',
    component: () => import('../views/Patient/AddPatientPage.vue'),
    meta: {
      auth: true,
      roles: ['GeneralPractitioner']
    }
  },
  {
    path: '/patient/zoeken',
    name: 'searchpatient',
    component: () => import('../views/Patient/PatientSearchPage.vue'),
    meta: {
      auth: true,
      roles: ['GeneralPractitioner', 'Nurse', 'Specialist', 'AdministrativeStaff']
    }
  },
  {
    path: '/patient/:patientId/doorverwijzen',
    name: 'patient-referral',
    component: () => import('../views/Patient/PatientReferralPage.vue'),
    meta: {
      auth: true,
      roles: ['GeneralPractitioner']
    }
  },
  {
    path: '/patient/doorverwijzingen',
    name: 'referral-overview',
    component: () => import('../views/Patient/PatientReferralOverview.vue'),
    meta: {
      auth: true,
      roles: ['Patient']
    }
  },
  {
    path: '/patient/doorverwijzing',
    name: 'patient-referral-booking',
    redirect: { name: 'referral-overview' },
  },
  {
    // Patient picks a specialist and a time slot for a referral treatment
    path: '/patient/verwijzingen/:referralTreatmentId/afspraak-plannen',
    name: 'patient-appointment-scheduling',
    component: () => import('../views/Patient/AppointmentSchedulePage.vue'),
    meta: { auth: true, roles: ['Patient'] },
    props: (route) => ({ referralTreatmentId: Number(route.params.referralTreatmentId) }),
  },
  {
    // Specialist books a follow-up directly after a completed appointment
    path: '/specialist/patienten/:patientId/afspraken/:previousAppointmentId/vervolgafspraak',
    name: 'specialist-follow-up-scheduling',
    component: () => import('../views/Patient/AppointmentSchedulePage.vue'),
    meta: { auth: true, roles: ['Specialist'] },
    props: (route) => ({
      patientId: Number(route.params.patientId),
      previousAppointmentId: Number(route.params.previousAppointmentId),
    }),
  },
  {
    // Patient moves an existing appointment to another time slot
    path: '/patient/afspraken/:appointmentId/verzetten',
    name: 'patient-appointment-reschedule',
    component: () => import('../views/Patient/AppointmentSchedulePage.vue'),
    meta: { auth: true, roles: ['Patient'] },
    props: (route) => ({ appointmentId: Number(route.params.appointmentId) }),
  },
  {
    path: '/admin/locaties',
    name: 'location-management',
    component: () => import('@/views/Systemadministrator/LocationManagementPage.vue'),
    meta: { auth: true, roles: ['SystemAdministrator'] },
  },
  {
    path: '/patient/profiel',
    name: 'patient-profile',
    component: () => import('../views/Patient/PatientProfilePage.vue'),
    meta: { auth: true, roles: ['Patient'] },
  },
  {
    path: '/specialist/afspraken',
    name: 'specialist-appointments',
    redirect: { name: 'specialist-agenda' },
  },
  {
    // Patient: own appointments
    path: '/patient/afspraken',
    name: 'patient-appointments',
    component: () => import('../views/Patient/PatientAppointmentsPage.vue'),
    meta: {
      auth: true,
      roles: ['Patient'],
    },
  },
  {
    // Administrative staff: appointments of a specific patient
    path: '/patienten/:patientId/afspraken',
    name: 'admin-patient-appointments',
    component: () => import('../views/Patient/PatientAppointmentsPage.vue'),
    meta: {
      auth: true,
      roles: ['AdministrativeStaff'],
    },
    props: true,
  },
  {
    // Specialist: weekly agenda
    path: '/specialist/agenda',
    name: 'specialist-agenda',
    component: () => import('../views/Specialist/SpecialistAgendaPage.vue'),
    meta: {
      auth: true,
      roles: ['Specialist'],
    },
  },
  {
    path: '/rol/management',
    name: 'rolManagement',
    component: () => import('../views/Systemadministrator/RolemanagementPage.vue'),
    meta: {
      auth: true,
      roles: ['SystemAdministrator'],
    }
  },
  {
    path: '/specialist/agenda-koppeling',
    name: 'google-calendar-settings',
    component: () => import('../views/Specialist/SpecialistCalendarSettings.vue'),
    meta: { auth: true, roles: ['Specialist'] },
  },
  {
    path: '/beheer/accounts/aanmaken',
    name: 'account-management',
    component: () => import('../views/Systemadministrator/AccountManagementPage.vue'),
    meta: {
      auth: true,
      roles: ['SystemAdministrator', 'AdministrativeStaff'],
    }
  },
  {
    path: '/beheer/praktijk-patienten/importeren',
    name: 'patient-practice-import',
    component: () => import('../views/Systemadministrator/PatientPracticeImportPage.vue'),
    meta: {
      auth: true,
      roles: ['SystemAdministrator'],
    }
  },
  // Medical record management
  {
    // Staff patient record page: medications, allergies and documents
    path: '/patienten/:patientId/dossier',
    name: 'patient-record',
    component: () => import('../views/Patient/PatientMedicalRecordPage.vue'),
    meta: { auth: true, roles: ['GeneralPractitioner', 'Specialist'] },
    props: (route) => ({ patientId: Number(route.params.patientId) }),
  },
  {
    path: '/patienten/:patientId/dossier/toevoegen',
    name: 'patient-record-add',
    component: () => import('../views/Patient/PatientRecordAddPage.vue'),
    meta: { auth: true, roles: ['GeneralPractitioner', 'Specialist', 'Nurse'] },
    props: (route) => ({ patientId: Number(route.params.patientId) }),
  },
  {
    path: '/patienten/:patientId/dossier/documenten/:recordItemId',
    name: 'patient-document-detail',
    component: () => import('../views/Patient/PatientDocumentDetailPage.vue'),
    meta: { auth: true, roles: ['Patient', 'GeneralPractitioner', 'Specialist'] },
    props: (route) => ({
      patientId: Number(route.params.patientId),
      recordItemId: Number(route.params.recordItemId),
    }),
  },
  {
    path: '/patient/medisch-dossier',
    name: 'patient-own-medical-record',
    component: () => import('../views/Patient/PatientMedicalRecordPage.vue'),
    meta: { auth: true, roles: ['Patient'] },
  },
  {
    path: '/patienten/:patientId/dossier/medicatie/nieuw',
    name: 'patient-medication-add',
    component: () => import('../views/Patient/PatientMedicationFormPage.vue'),
    meta: { auth: true, roles: ['GeneralPractitioner'] },
    props: (route) => ({ patientId: Number(route.params.patientId) }),
  },
  {
    path: '/patienten/:patientId/dossier/medicatie/:medicationId/wijzigen',
    name: 'patient-medication-edit',
    component: () => import('../views/Patient/PatientMedicationFormPage.vue'),
    meta: { auth: true, roles: ['GeneralPractitioner'] },
    props: (route) => ({
      patientId: Number(route.params.patientId),
      medicationId: Number(route.params.medicationId),
    }),
  },
  {
    path: '/patienten/:patientId/dossier/allergie/nieuw',
    name: 'patient-allergy-add',
    component: () => import('../views/Patient/PatientAllergyFormPage.vue'),
    meta: { auth: true, roles: ['GeneralPractitioner'] },
    props: (route) => ({ patientId: Number(route.params.patientId) }),
  },
  {
    path: '/patienten/:patientId/dossier/allergie/:allergyId/wijzigen',
    name: 'patient-allergy-edit',
    component: () => import('../views/Patient/PatientAllergyFormPage.vue'),
    meta: { auth: true, roles: ['GeneralPractitioner'] },
    props: (route) => ({
      patientId: Number(route.params.patientId),
      allergyId: Number(route.params.allergyId),
    }),
  },
  {
    path: '/openstaande-activaties',
    name: 'pending-activations',
    component: () => import('../views/PendingActivationsPage.vue'),
    meta: {
      auth: true,
      roles: ['GeneralPractitioner', 'SystemAdministrator'],
    }
  },
  {
    path: '/patient/toegang',
    name: 'patient-record-access',
    component: () => import('@/views/Patient/RecordAccessPage.vue'),
    meta: { auth: true, roles: ['Patient'] },
  },
  {
    path: '/access-denied',
    name: 'accessDenied',
    component: () => import('../views/AccessDeniedPage.vue'),
    meta: { auth: true },
  }
]

const router = createRouter({
  history: createWebHistory(),
  routes,
  scrollBehavior(to, from, savedPosition) {
    if (savedPosition) {
      return savedPosition
    } else {
      return { top: 0 }
    }
  }
})

// The API returns empty lists for both an empty record and a missing grant.
// Only open the specialist view when the server returns a visible item.
async function hasVisibleRecordItems(patientId) {
  if (!/^[1-9]\d*$/.test(patientId)) return false

  try {
    for (const section of ['medications', 'allergies', 'record-items', 'record-items/treatment-history']) {
      const { data } = await api.get(`/patient/${patientId}/${section}`)
      if (Array.isArray(data) && data.length > 0) return true
    }
  } catch {
    return false
  }
  return false
}

router.beforeEach(async (to, from, next) => {
  const token = localStorage.getItem('token');
  const isAuthenticated = !!token;

  let userRole = '';
  if (token) {
    const decodedToken = parseJwt(token);

    userRole = decodedToken?.role || '';
  }

  if (to.meta.auth && !isAuthenticated) {
    // Redirect to login if route requires authentication and user is not logged in
    next({ name: 'login' })
  } else if (to.name === 'login' && isAuthenticated) {
    // Redirect to dashboard if user is already logged in and tries to access login
    next({ name: 'dashboard' })
  } else if (to.meta.roles && !to.meta.roles.includes(userRole)) {
    next({ name: 'accessDenied' })
  } else if (to.name === 'patient-record' && userRole === 'Specialist'
    && !(await hasVisibleRecordItems(to.params.patientId))) {
    next({ name: 'accessDenied' })
  } else {
    // Allow navigation
    next()
  }
})
router.afterEach(() => {
  setTimeout(() => {
    const resetter = document.getElementById('focus-resetter')
    if (resetter) {
      resetter.focus()
    }
  }, 50)
})

export default router
