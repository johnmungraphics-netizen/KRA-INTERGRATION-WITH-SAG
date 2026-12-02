<template>
    <div class="device-list">
      <div class="header flex items-center justify-between p-4 bg-white border-b">
        <h2 class="text-xl font-semibold">Fiscal Devices</h2>
        <button 
          @click="openAddDevice"
          class="px-4 py-2 bg-blue-600 text-white rounded hover:bg-blue-700">
          Add Device
        </button>
      </div>
  
      <div class="devices-grid grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-4 p-4">
        <div 
          v-for="device in devices" 
          :key="device.serialNumber"
          class="device-card bg-white rounded-lg shadow p-4">
          <div class="flex items-center justify-between mb-4">
            <h3 class="text-lg font-medium">{{ device.serialNumber }}</h3>
            <span 
              :class="[
                'px-2 py-1 rounded text-sm', 
                device.isOnline ? 'bg-green-100 text-green-800' : 'bg-red-100 text-red-800'
              ]">
              {{ device.isOnline ? 'Online' : 'Offline' }}
            </span>
          </div>
  
          <div class="grid grid-cols-2 gap-4 mb-4">
            <div class="stat-item">
              <span class="text-sm text-gray-600">IP Address</span>
              <p class="font-medium">{{ device.ipAddress }}</p>
            </div>
            <div class="stat-item">
              <span class="text-sm text-gray-600">Pending</span>
              <p class="font-medium">{{ device.pendingCount }}</p>
            </div>
            <div class="stat-item">
              <span class="text-sm text-gray-600">Last EOD</span>
              <p class="font-medium">{{ formatDate(device.metrics.LastEODDate) }}</p>
            </div>
            <div class="stat-item">
              <span class="text-sm text-gray-600">Last Invoice</span>
              <p class="font-medium">{{ device.metrics.LastInvoiceNumber }}</p>
            </div>
          </div>
  
          <div class="flex space-x-2">
            <button 
              @click="testConnection(device)"
              class="flex-1 px-3 py-2 bg-gray-100 rounded hover:bg-gray-200">
              Test Connection
            </button>
            <button 
              @click="viewDiagnostics(device)"
              class="flex-1 px-3 py-2 bg-gray-100 rounded hover:bg-gray-200">
              Diagnostics
            </button>
          </div>
        </div>
      </div>
  
      <!-- Add/Edit Device Modal -->
      <div v-if="showDeviceModal" class="modal">
        <div class="modal-content bg-white rounded-lg p-6">
          <h3 class="text-xl font-semibold mb-4">
            {{ editingDevice ? 'Edit Device' : 'Add Device' }}
          </h3>
          
          <form @submit.prevent="saveDevice">
            <div class="grid grid-cols-2 gap-4">
              <div class="form-group">
                <label class="block text-sm font-medium mb-1">IP Address</label>
                <input 
                  v-model="deviceForm.ipAddress"
                  type="text"
                  class="w-full p-2 border rounded">
              </div>
              <div class="form-group">
                <label class="block text-sm font-medium mb-1">Port</label>
                <input 
                  v-model="deviceForm.port"
                  type="number"
                  class="w-full p-2 border rounded">
              </div>
              <div class="form-group">
                <label class="block text-sm font-medium mb-1">Serial Number</label>
                <input 
                  v-model="deviceForm.serialNumber"
                  type="text"
                  class="w-full p-2 border rounded">
              </div>
              <div class="form-group">
                




                <label class="block text-sm font-medium mb-1">Password</label>
              <input 
                v-model="deviceForm.password"
                type="password"
                class="w-full p-2 border rounded">
            </div>
          </div>

          <div class="form-group mt-4">
            <label class="block text-sm font-medium mb-1">Location Mappings</label>
            <div v-for="(location, index) in deviceForm.locations" :key="index" class="flex space-x-2 mb-2">
              <input 
                v-model="location.locationName"
                type="text"
                placeholder="Location Name"
                class="flex-1 p-2 border rounded">
              <input 
                v-model="location.filterCondition"
                type="text"
                placeholder="Filter Condition"
                class="flex-1 p-2 border rounded">
              <button 
                @click="removeLocation(index)"
                type="button"
                class="px-3 py-2 bg-red-100 text-red-600 rounded hover:bg-red-200">
                Remove
              </button>
            </div>
            <button 
              @click="addLocation"
              type="button"
              class="px-3 py-2 bg-gray-100 rounded hover:bg-gray-200">
              Add Location
            </button>
          </div>

          <div class="mt-6 flex justify-end space-x-3">
            <button 
              type="button"
              @click="closeModal"
              class="px-4 py-2 border rounded hover:bg-gray-100">
              Cancel
            </button>
            <button 
              type="submit"
              class="px-4 py-2 bg-blue-600 text-white rounded hover:bg-blue-700">
              Save Device
            </button>
          </div>
        </form>
      </div>
    </div>

    <!-- Diagnostics Modal -->
    <div v-if="showDiagnosticsModal" class="modal">
      <div class="modal-content bg-white rounded-lg p-6">
        <h3 class="text-xl font-semibold mb-4">Device Diagnostics</h3>
        
        <div v-if="diagnosticsLoading" class="flex justify-center">
          <div class="loader">Loading...</div>
        </div>
        
        <div v-else-if="diagnosticsError" class="text-red-600">
          {{ diagnosticsError }}
        </div>
        
        <div v-else>
          <div class="grid grid-cols-2 gap-4">
            <div v-for="(value, key) in currentDiagnostics" :key="key" class="stat-item">
              <span class="text-sm text-gray-600">{{ formatKey(key) }}</span>
              <p class="font-medium">{{ value }}</p>
            </div>
          </div>
        </div>

        <div class="mt-6 flex justify-end">
          <button 
            @click="closeDiagnostics"
            class="px-4 py-2 bg-gray-100 rounded hover:bg-gray-200">
            Close
          </button>
        </div>
      </div>
    </div>
  </div>
</template>

<script>
import { ref, onMounted, onUnmounted } from 'vue';
import { useSignalR } from '@/composables/useSignalR';
import api from '@/services/api';

export default {
  name: 'DeviceList',
  
  setup() {
    const devices = ref([]);
    const showDeviceModal = ref(false);
    const showDiagnosticsModal = ref(false);
    const deviceForm = ref(getEmptyDeviceForm());
    const editingDevice = ref(null);
    const currentDiagnostics = ref(null);
    const diagnosticsLoading = ref(false);
    const diagnosticsError = ref(null);

    const { connection } = useSignalR();

    onMounted(async () => {
      await loadDevices();
      setupSignalRListeners();
    });

    onUnmounted(() => {
      removeSignalRListeners();
    });

    function getEmptyDeviceForm() {
      return {
        ipAddress: '',
        port: 8000,
        password: '',
        serialNumber: '',
        locations: []
      };
    }

    async function loadDevices() {
      try {
        const response = await api.get('/devices');
        devices.value = response.data;
      } catch (error) {
        console.error('Error loading devices:', error);
      }
    }

    function setupSignalRListeners() {
      connection.on('ReceiveDeviceStatus', (status) => {
        const device = devices.value.find(d => d.serialNumber === status.deviceSerial);
        if (device) {
          Object.assign(device, status);
        }
      });
    }

    function removeSignalRListeners() {
      connection.off('ReceiveDeviceStatus');
    }

    async function testConnection(device) {
      try {
        await api.post(`/devices/${device.serialNumber}/test`);
        // Show success notification
      } catch (error) {
        // Show error notification
        console.error('Connection test failed:', error);
      }
    }

    async function viewDiagnostics(device) {
      diagnosticsLoading.value = true;
      diagnosticsError.value = null;
      showDiagnosticsModal.value = true;
      
      try {
        const response = await api.get(`/devices/${device.serialNumber}/diagnostics`);
        currentDiagnostics.value = response.data;
      } catch (error) {
        diagnosticsError.value = 'Failed to load diagnostics';
        console.error('Error loading diagnostics:', error);
      } finally {
        diagnosticsLoading.value = false;
      }
    }

    // Other methods
    
    return {
      devices,
      showDeviceModal,
      showDiagnosticsModal,
      deviceForm,
      editingDevice,
      currentDiagnostics,
      diagnosticsLoading,
      diagnosticsError,
      testConnection,
      viewDiagnostics,
      // ... other methods
    };
  }
};
</script>

<style scoped>
.modal {
  @apply fixed inset-0 flex items-center justify-center bg-black bg-opacity-50;
}

.modal-content {
  @apply max-w-2xl w-full mx-4;
}

.loader {
  @apply w-8 h-8 border-4 border-blue-600 border-t-transparent rounded-full animate-spin;
}
</style>