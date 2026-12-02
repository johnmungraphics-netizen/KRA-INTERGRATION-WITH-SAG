<template>
    <div class="transaction-monitor">
      <div class="header flex items-center justify-between p-4 bg-white border-b">
        <h2 class="text-xl font-semibold">Transaction Monitor</h2>
        <div class="flex space-x-4">
          <button 
            @click="retryFailed"
            class="px-4 py-2 bg-blue-600 text-white rounded hover:bg-blue-700"
            :disabled="!hasFailedTransactions">
            Retry Failed
          </button>
          <button 
            @click="refreshData"
            class="px-4 py-2 bg-gray-100 rounded hover:bg-gray-200">
            Refresh
          </button>
        </div>
      </div>
  
      <!-- Statistics Cards -->
      <div class="stats-grid grid grid-cols-1 md:grid-cols-4 gap-4 p-4">
        <div 
          v-for="stat in statistics" 
          :key="stat.label"
          class="stat-card bg-white rounded-lg shadow p-4">
          <span class="text-sm text-gray-600">{{ stat.label }}</span>
          <p class="text-2xl font-semibold">{{ stat.value }}</p>
          <span 
            :class="[
              'text-sm',
              stat.trend > 0 ? 'text-green-600' : 'text-red-600'
            ]">
            {{ formatTrend(stat.trend) }}
          </span>
        </div>
      </div>
  
      <!-- Filters -->
      <div class="filters bg-white p-4 border-t border-b">
        <div class="grid grid-cols-1 md:grid-cols-4 gap-4">
          <div class="form-group">
            <label class="block text-sm font-medium mb-1">Status</label>
            <select 
              v-model="filters.status"
              class="w-full p-2 border rounded">
              <option value="">All</option>
              <option value="pending">Pending</option>
              <option value="processing">Processing</option>
              <option value="completed">Completed</option>
              <option value="failed">Failed</option>
            </select>
          </div>
          
          <div class="form-group">
            <label class="block text-sm font-medium mb-1">Device</label>
            <select 
              v-model="filters.deviceId"
              class="w-full p-2 border rounded">
              <option value="">All Devices</option>
              <option 
                v-for="device in devices" 
                :key="device.serialNumber"
                :value="device.serialNumber">
                {{ device.serialNumber }}
              </option>
            </select>
          </div>
          
          <div class="form-group">
            <label class="block text-sm font-medium mb-1">Date Range</label>
            <div class="flex space-x-2">
              <input 
                v-model="filters.startDate"
                type="date"
                class="flex-1 p-2 border rounded">
              <input 
                v-model="filters.endDate"
                type="date"
                class="flex-1 p-2 border rounded">
            </div>
          </div>
          
          <div class="form-group flex items-end">
            <button 
              @click="applyFilters"
              class="w-full px-4 py-2 bg-blue-600 text-white rounded hover:bg-blue-700">
              Apply Filters
            </button>
          </div>
        </div>
      </div>
  
      <!-- Transactions Table -->
      <div class="overflow-x-auto">
        <table class="w-full bg-white">
          <thead>
            <tr class="border-b">
              <th class="px-4 py-3 text-left">Transaction ID</th>
              <th class="px-4 py-3 text-left">Document</th>
              <th class="px-4 py-3 text-left">Status</th>
              <th class="px-4 py-3 text-left">Device</th>
              <th class="px-4 py-3 text-left">Time</th>
              <th class="px-4 py-3 text-left">Retries</th>
              <th class="px-4 py-3 text-left">Actions</th>
            </tr>
          </thead>
          <tbody>
            <tr 
              v-for="transaction in transactions" 
              :key="transaction.id"
              class="border-b hover:bg-gray-50">
              <td class="px-4 py-3">{{ transaction.id }}</td>
              <td class="px-4 py-3">{{ transaction.documentNumber }}</td>
              <td class="px-4 py-3">
                <span 
                  :class="[
                    'px-2 py-1 rounded text-sm',
                    getStatusClass(transaction.status)
                  ]">
                  {{ transaction.status }}
                </span>
              </td>
              <td class="px-4 py-3">{{ transaction.device }}</td>
              <td class="px-4 py-3">{{ formatDateTime(transaction.timestamp) }}</td>
              <td class="px-4 py-3">{{ transaction.retryCount }}</td>
              <td class="px-4 py-3">
                <div class="flex space-x-2">
                  <button 
                    @click="viewDetails(transaction)"
                    class="px-3 py-1 bg-gray-100 rounded hover:bg-gray-200">
                    Details
                  </button>
                  <button 
                    v-if="transaction.status === 'failed'"
                    @click="retryTransaction(transaction)"
                    class="px-3 py-1 bg-blue-100 text-blue-600 rounded hover:bg-blue-200">
                    Retry
                  </button>
                </div>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
  
      <!-- Pagination -->
      <div class="flex items-center justify-between p-4 border-t">
        <div class="text-sm text-gray-600">
          Showing {{ paginationInfo.start }} to {{ paginationInfo.end }} 
          of {{ paginationInfo.total }} transactions
        </div>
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
  
      <!-- Transaction Details Modal -->
      <div v-if="showDetailsModal" class="modal">
        <div class="modal-content bg-white rounded-lg p-6">
          <h3 class="text-xl font-semibold mb-4">Transaction Details</h3>
          
          <div v-if="selectedTransaction" class="grid grid-cols-2 gap-4">
            <div class="col-span-2">
              <pre class="bg-gray-100 p-4 rounded overflow-auto">
                {{ JSON.stringify(selectedTransaction.data, null, 2) }}
              </pre>
            </div>
            
            <div v-if="selectedTransaction.error" class="col-span-2">


              <h4 class="font-medium text-red-600 mb-2">Error Details</h4>
            <div class="bg-red-50 p-4 rounded">
              <p>{{ selectedTransaction.error }}</p>
            </div>
          </div>

          <div class="col-span-2 border-t pt-4">
            <h4 class="font-medium mb-2">Processing Timeline</h4>
            <div class="timeline">
              <div 
                v-for="event in selectedTransaction.timeline" 
                :key="event.timestamp"
                class="timeline-item flex space-x-4 mb-2">
                <div class="text-sm text-gray-600">
                  {{ formatDateTime(event.timestamp) }}
                </div>
                <div>{{ event.description }}</div>
              </div>
            </div>
          </div>
        </div>

        <div class="mt-6 flex justify-end space-x-3">
          <button 
            @click="closeDetails"
            class="px-4 py-2 bg-gray-100 rounded hover:bg-gray-200">
            Close
          </button>
        </div>
      </div>
    </div>
  </div>
</template>

<script>
import { ref, onMounted, onUnmounted, computed } from 'vue';
import { useSignalR } from '@/composables/useSignalR';
import api from '@/services/api';
import { useStore } from 'vuex';

export default {
  name: 'TransactionMonitor',
  
  setup() {
    const store = useStore();
    const transactions = ref([]);
    const statistics = ref([]);
    const filters = ref({
      status: '',
      deviceId: '',
      startDate: '',
      endDate: ''
    });
    const currentPage = ref(1);
    const totalPages = ref(1);
    const pageSize = 50;
    const showDetailsModal = ref(false);
    const selectedTransaction = ref(null);
    const { connection } = useSignalR();

    // Computed properties
    const hasFailedTransactions = computed(() => {
      return transactions.value.some(t => t.status === 'failed');
    });

    const paginationInfo = computed(() => {
      const total = store.state.transactions.total;
      const start = (currentPage.value - 1) * pageSize + 1;
      const end = Math.min(start + pageSize - 1, total);
      return { start, end, total };
    });

    // Methods
    async function loadTransactions() {
      try {
        const response = await api.get('/transactions', {
          params: {
            ...filters.value,
            page: currentPage.value,
            pageSize
          }
        });
        transactions.value = response.data.items;
        totalPages.value = response.data.totalPages;
      } catch (error) {
        console.error('Error loading transactions:', error);
      }
    }

    async function loadStatistics() {
      try {
        const response = await api.get('/transactions/statistics', {
          params: {
            startDate: filters.value.startDate,
            endDate: filters.value.endDate
          }
        });
        statistics.value = [
          {
            label: 'Pending',
            value: response.data.statusCounts.pending || 0,
            trend: calculateTrend('pending')
          },
          {
            label: 'Processing',
            value: response.data.statusCounts.processing || 0,
            trend: 0
          },
          {
            label: 'Completed',
            value: response.data.statusCounts.completed || 0,
            trend: calculateTrend('completed')
          },
          {
            label: 'Failed',
            value: response.data.statusCounts.failed || 0,
            trend: calculateTrend('failed')
          }
        ];
      } catch (error) {
        console.error('Error loading statistics:', error);
      }
    }

    function setupSignalRListeners() {
      connection.on('ReceiveTransactionUpdate', (status) => {
        updateTransaction(status);
        updateStatistics(status);
      });
    }

    function updateTransaction(status) {
      const index = transactions.value.findIndex(t => t.id === status.transactionId);
      if (index !== -1) {
        transactions.value[index] = {
          ...transactions.value[index],
          ...status
        };
      } else if (shouldAddNewTransaction(status)) {
        transactions.value.unshift(status);
      }
    }

    function shouldAddNewTransaction(status) {
      // Add new transaction if it matches current filters
      if (filters.value.status && status.status !== filters.value.status) return false;
      if (filters.value.deviceId && status.device !== filters.value.deviceId) return false;
      return true;
    }

    function updateStatistics(status) {
      // Update statistics based on transaction status change
      loadStatistics();
    }

    async function retryFailed() {
      try {
        await api.post('/transactions/retry');
        await loadTransactions();
        await loadStatistics();
      } catch (error) {
        console.error('Error retrying failed transactions:', error);
      }
    }

    async function retryTransaction(transaction) {
      try {
        await api.post(`/transactions/retry`, {
          transactionIds: [transaction.id]
        });
        await loadTransactions();
      } catch (error) {
        console.error('Error retrying transaction:', error);
      }
    }

    function viewDetails(transaction) {
      selectedTransaction.value = transaction;
      showDetailsModal.value = true;
    }

    // Event handlers and utility functions
    function formatDateTime(timestamp) {
      return new Date(timestamp).toLocaleString();
    }

    function formatTrend(trend) {
      if (trend === 0) return '−';
      return trend > 0 ? `↑ ${trend}%` : `↓ ${Math.abs(trend)}%`;
    }

    function getStatusClass(status) {
      return {
        'pending': 'bg-yellow-100 text-yellow-800',
        'processing': 'bg-blue-100 text-blue-800',
        'completed': 'bg-green-100 text-green-800',
        'failed': 'bg-red-100 text-red-800'
      }[status] || 'bg-gray-100 text-gray-800';
    }

    // Lifecycle hooks
    onMounted(async () => {
      await loadTransactions();
      await loadStatistics();
      setupSignalRListeners();
    });

    onUnmounted(() => {
      connection.off('ReceiveTransactionUpdate');
    });

    return {
      transactions,
      statistics,
      filters,
      currentPage,
      totalPages,
      showDetailsModal,
      selectedTransaction,
      hasFailedTransactions,
      paginationInfo,
      loadTransactions,
      loadStatistics,
      retryFailed,
      retryTransaction,
      viewDetails,
      formatDateTime,
      formatTrend,
      getStatusClass
    };
  }
};
</script>

<style scoped>
.modal {
  @apply fixed inset-0 flex items-center justify-center bg-black bg-opacity-50;
}

.modal-content {
  @apply max-w-4xl w-full mx-4 max-h-[90vh] overflow-auto;
}

.timeline-item:not(:last-child) {
  @apply border-l-2 border-gray-200 pl-4 ml-2;
}
</style>