import axios from 'axios';

// Create axios instance with default config
const api = axios.create({
  baseURL: '/api/v1',
  timeout: 30000,
  headers: {
    'Content-Type': 'application/json'
  }
});

// Response interceptor for error handling
api.interceptors.response.use(
  response => response,
  error => {
    const { response } = error;
    
    // Handle network errors
    if (!response) {
      return Promise.reject({
        code: 'NETWORK_ERROR',
        message: 'Network error occurred. Please check your connection.'
      });
    }

    // Handle API errors
    const errorResponse = {
      code: response.data?.error?.code || 'API_ERROR',
      message: response.data?.error?.message || 'An unexpected error occurred',
      details: response.data?.error?.details,
      status: response.status
    };

    return Promise.reject(errorResponse);
  }
);

export const TransactionService = {
  async getTransactions(params = {}) {
    const response = await api.get('/transactions', { params });
    return response.data;
  },

  async getTransactionById(id) {
    const response = await api.get(`/transactions/${id}`);
    return response.data;
  },

  async retryTransaction(id) {
    const response = await api.post(`/transactions/${id}/retry`);
    return response.data;
  }
};

export const DeviceService = {
  async getDevices() {
    const response = await api.get('/devices');
    return response.data;
  },

  async getDeviceStatus(deviceId) {
    const response = await api.get(`/devices/${deviceId}/status`);
    return response.data;
  },

  async testDeviceConnection(deviceId) {
    const response = await api.post(`/devices/${deviceId}/test-connection`);
    return response.data;
  },

  async updateDeviceConfig(deviceId, config) {
    const response = await api.put(`/devices/${deviceId}/config`, config);
    return response.data;
  }
};

export const MonitoringService = {
  async getSystemHealth() {
    const response = await api.get('/monitoring/health');
    return response.data;
  },

  async getAlerts(params = {}) {
    const response = await api.get('/monitoring/alerts', { params });
    return response.data;
  },

  async acknowledgeAlert(alertId) {
    const response = await api.post(`/monitoring/alerts/${alertId}/acknowledge`);
    return response.data;
  },

  async getQueueStatus() {
    const response = await api.get('/monitoring/queue/status');
    return response.data;
  },

  async retryFailedTransactions() {
    const response = await api.post('/monitoring/queue/retry-failed');
    return response.data;
  }
};

export const ReportingService = {
  async generateReport(params = {}) {
    const response = await api.get('/reports/generate', { 
      params,
      responseType: 'blob'
    });
    return response.data;
  },

  async getTransactionStatistics(params = {}) {
    const response = await api.get('/reports/statistics', { params });
    return response.data;
  }
};

// Error types for better error handling
export const ErrorTypes = {
  NETWORK_ERROR: 'NETWORK_ERROR',
  API_ERROR: 'API_ERROR',
  VALIDATION_ERROR: 'VALIDATION_ERROR',
  DEVICE_ERROR: 'DEVICE_ERROR',
  UNAUTHORIZED: 'UNAUTHORIZED'
};

// Utility functions
export const handleError = (error) => {
  console.error('API Error:', error);

  // Return standardized error object
  return {
    type: error.code || ErrorTypes.API_ERROR,
    message: error.message || 'An unexpected error occurred',
    details: error.details,
    status: error.status
  };
};