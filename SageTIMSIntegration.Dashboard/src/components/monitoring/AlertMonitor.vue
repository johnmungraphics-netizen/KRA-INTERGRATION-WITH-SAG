<template>
    <div class="alert-monitor">
      <div class="header flex items-center justify-between p-4 bg-white border-b">
        <h2 class="text-xl font-semibold">System Alerts</h2>
        <div class="flex space-x-4">
          <div class="flex items-center space-x-2">
            <label class="text-sm text-gray-600">Show</label>
            <select 
              v-model="filters.severity"
              class="p-2 border rounded">
              <option value="">All Severities</option>
              <option value="Critical">Critical</option>
              <option value="Warning">Warning</option>
              <option value="Info">Info</option>
            </select>
          </div>
          <button 
            @click="acknowledgeAll"
            class="px-4 py-2 bg-blue-600 text-white rounded hover:bg-blue-700"
            :disabled="!hasUnacknowledgedAlerts">
            Acknowledge All
          </button>
        </div>
      </div>
  
      <!-- Active Alerts Section -->
      <div class="p-4">
        <h3 class="text-lg font-medium mb-4">Active Alerts</h3>
        <div class="grid gap-4">
          <div 
            v-for="alert in activeAlerts" 
            :key="alert.alertId"
            :class="[
              'alert-card p-4 rounded-lg shadow',
              getAlertClass(alert.severity)
            ]">
            <div class="flex justify-between items-start mb-2">
              <div>
                <h4 class="font-medium">{{ alert.title }}</h4>
                <p class="text-sm opacity-90">{{ alert.description }}</p>
              </div>
              <div class="flex items-center space-x-2">
                <span class="text-sm">{{ formatDateTime(alert.timestamp) }}</span>
                <button 
                  v-if="!alert.acknowledged"
                  @click="acknowledgeAlert(alert)"
                  class="px-3 py-1 bg-white bg-opacity-20 rounded hover:bg-opacity-30">
                  Acknowledge
                </button>
              </div>
            </div>
            
            <div v-if="alert.context" class="mt-2 text-sm">
              <button 
                @click="alert.showDetails = !alert.showDetails"
                class="flex items-center space-x-1">
                <span>{{ alert.showDetails ? 'Hide' : 'Show' }} Details</span>
                <svg 
                  :class="[
                    'w-4 h-4 transform transition-transform',
                    alert.showDetails ? 'rotate-180' : ''
                  ]"
                  fill="none" 
                  stroke="currentColor" 
                  viewBox="0 0 24 24">
                  <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M19 9l-7 7-7-7" />
                </svg>
              </button>
              <div v-show="alert.showDetails" class="mt-2">
                <pre class="bg-black bg-opacity-10 p-2 rounded overflow-auto">
                  {{ JSON.stringify(alert.context, null, 2) }}
                </pre>
              </div>
            </div>
          </div>
        </div>
      </div>
  
      <!-- Alert History -->
      <div class="p-4 border-t">
        <h3 class="text-lg font-medium mb-4">Alert History</h3>
        <div class="overflow-x-auto">
          <table class="w-full">
            <thead>
              <tr class="text-left border-b">
                <th class="px-4 py-2">Time</th>
                <th class="px-4 py-2">Severity</th>
                <th class="px-4 py-2">Title</th>
                <th class="px-4 py-2">Description</th>
                <th class="px-4 py-2">Status</th>
              </tr>
            </thead>
            <tbody>
              <tr 
                v-for="alert in alertHistory" 
                :key="`${alert.alertId}-${alert.timestamp}`"
                class="border-b">
                <td class="px-4 py-2 text-sm">{{ formatDateTime(alert.timestamp) }}</td>
                <td class="px-4 py-2">
                  <span 
                    :class="[
                      'px-2 py-1 rounded text-sm',
                      getSeverityClass(alert.severity)
                    ]">
                    {{ alert.severity }}
                  </span>
                </td>
                <td class="px-4 py-2">{{ alert.title }}</td>
                <td class="px-4 py-2 text-sm">{{ alert.description }}</td>
                <td class="px-4 py-2 text-sm">
                  {{ alert.acknowledged ? 'Acknowledged' : 'Pending' }}
                </td>
              </tr>
            </tbody>
          </table>
        </div>
        
        <!-- Pagination -->
        <div class="mt-4 flex justify-between items-center">
          <span class="text-sm text-gray-600">
            Showing {{ (currentPage - 1) * pageSize + 1 }} to 
            {{ Math.min(currentPage * pageSize, totalAlerts) }} 
            of {{ totalAlerts }} alerts
          </span>
          <div class="flex space-x-2">
            <button 
              @click="previousPage"
              :disabled="currentPage === 1"
              class="px-3 py-1 bg-gray-100 rounded hover:bg-gray-200 disabled:opacity-50">
              Previous
            </button>
            <button 
              @click="nextPage"
              :disabled="currentPage === totalPages"
              class="px-3 py-1 bg-gray-100 rounded hover:bg-gray-200 disabled:opacity-50">
              Next
            </button>
          </div>
        </div>
      </div>
    </div>
  </template>
  
  <script lang="ts">
  import { defineComponent, ref, onMounted, onUnmounted, computed } from 'vue';
  import { useSignalR } from '@/composables/useSignalR';
  import api from '@/services/api';
  
  export default defineComponent({
    name: 'AlertMonitor',
  
    setup() {
      const { connection } = useSignalR();
      const activeAlerts = ref<any[]>([]);
      const alertHistory = ref<any[]>([]);
      const currentPage = ref(1);
      const pageSize = 20;
      const totalAlerts = ref(0);
      const filters = ref({
        severity: '',
        startDate: '',
        endDate: ''
      });
  
      // Computed properties
      const hasUnacknowledgedAlerts = computed(() => {
        return activeAlerts.value.some(alert => !alert.acknowledged);
      });
  
      const totalPages = computed(() => {
        return Math.ceil(totalAlerts.value / pageSize);
      });
  
      // Methods
      async function loadAlerts() {
        try {
          const [activeResponse, historyResponse] = await Promise.all([
            api.get('/alerts/active', { params: filters.value }),
            api.get('/alerts/history', {
              params: {
                ...filters.value,
                page: currentPage.value,
                pageSize
              }
            })
          ]);
  
          activeAlerts.value = activeResponse.data.map((alert: any) => ({
            ...alert,
            showDetails: false
          }));
  
          alertHistory.value = historyResponse.data.items;
          totalAlerts.value = historyResponse.data.total;
        } catch (error) {
          console.error('Error loading alerts:', error);
        }
      }
  
      async function acknowledgeAlert(alert: any) {
        try {
          await api.post(`/alerts/${alert.alertId}/acknowledge`);
          alert.acknowledged = true;
          await loadAlerts();
        } catch (error) {
          console.error('Error acknowledging alert:', error);
        }
      }
  
      async function acknowledgeAll() {
        try {
          await api.post('/alerts/acknowledge-all');
          await loadAlerts();
        } catch (error) {
          console.error('Error acknowledging all alerts:', error);
        }
      }
  
      function setupSignalRListeners() {
        connection.on('ReceiveAlert', (alert: any) => {
          if (!alert.acknowledged) {
            activeAlerts.value.unshift({
              ...alert,
              showDetails: false
            });
          }
          loadAlerts(); // Refresh history
        });
      }
  
      function getAlertClass(severity: string) {
        return {
          'Critical': 'bg-red-100 text-red-900',
          'Warning': 'bg-yellow-100 text-yellow-900',
          'Info': 'bg-blue-100 text-blue-900'
        }[severity] || 'bg-gray-100 text-gray-900';
      }
  
      function getSeverityClass(severity: string) {
        return {
          'Critical': 'bg-red-100 text-red-800',
          'Warning': 'bg-yellow-100 text-yellow-800',
          'Info': 'bg-blue-100 text-blue-800'
        }[severity] || 'bg-gray-100 text-gray-800';
      }
  
      function formatDateTime(timestamp: string) {
        return new Date(timestamp).toLocaleString();
      }
  
      // Lifecycle hooks
      onMounted(() => {
        loadAlerts();
        setupSignalRListeners();
      });
  
      onUnmounted(() => {
        connection.off('ReceiveAlert');
      });
  
      return {
        activeAlerts,
        alertHistory,
        currentPage,
        pageSize,
        totalAlerts,
        filters,
        hasUnacknowledgedAlerts,
        totalPages,
        acknowledgeAlert,
        acknowledgeAll,
        getAlertClass,
        getSeverityClass,
        formatDateTime
      };
    }
  });
  </script>
  
  <style scoped>
  .alert-monitor {
    @apply bg-gray-50 min-h-screen;
  }
  
  .alert-card {
    @apply transition-all duration-200;
  }
  
  .alert-card:hover {
    @apply transform -translate-y-1;
  }
  </style>