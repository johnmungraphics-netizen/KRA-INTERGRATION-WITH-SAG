import { defineStore } from 'pinia';
import api from '@/services/api';

interface TransactionState {
  transactions: any[];
  total: number;
  currentPage: number;
  pageSize: number;
  loading: boolean;
  error: string | null;
  filters: {
    status: string;
    deviceId: string;
    startDate: string;
    endDate: string;
  };
  statistics: {
    statusCounts: Record<string, number>;
    averageProcessingTimes: Record<string, number>;
  };
}

export const useTransactionStore = defineStore('transactions', {
  state: (): TransactionState => ({
    transactions: [],
    total: 0,
    currentPage: 1,
    pageSize: 50,
    loading: false,
    error: null,
    filters: {
      status: '',
      deviceId: '',
      startDate: '',
      endDate: ''
    },
    statistics: {
      statusCounts: {},
      averageProcessingTimes: {}
    }
  }),

  getters: {
    totalPages: (state) => Math.ceil(state.total / state.pageSize),
    
    hasFailedTransactions: (state) => {
      return state.transactions.some(t => t.status === 'failed');
    },

    pendingCount: (state) => state.statistics.statusCounts['pending'] || 0,
    failedCount: (state) => state.statistics.statusCounts['failed'] || 0,
    
    averageProcessingTime: (state) => {
      const times = Object.values(state.statistics.averageProcessingTimes);
      if (times.length === 0) return 0;
      return times.reduce((a, b) => a + b, 0) / times.length;
    }
  },

  actions: {
    async fetchTransactions() {
      this.loading = true;
      this.error = null;

      try {
        const response = await api.get('/transactions', {
          params: {
            ...this.filters,
            page: this.currentPage,
            pageSize: this.pageSize
          }
        });

        this.transactions = response.data.items;
        this.total = response.data.totalItems;
      } catch (error) {
        this.error = 'Failed to load transactions';
        console.error('Error fetching transactions:', error);
      } finally {
        this.loading = false;
      }
    },

    async fetchStatistics() {
      try {
        const response = await api.get('/transactions/statistics', {
          params: {
            startDate: this.filters.startDate,
            endDate: this.filters.endDate
          }
        });

        this.statistics = response.data;
      } catch (error) {
        console.error('Error fetching statistics:', error);
      }
    },

    async retryTransaction(transactionId: number) {
      try {
        await api.post(`/transactions/retry`, {
          transactionIds: [transactionId]
        });
        await this.fetchTransactions();
        await this.fetchStatistics();
      } catch (error) {
        console.error('Error retrying transaction:', error);
        throw error;
      }
    },

    async retryFailedTransactions() {
      try {
        await api.post('/transactions/retry');
        await this.fetchTransactions();
        await this.fetchStatistics();
      } catch (error) {
        console.error('Error retrying failed transactions:', error);
        throw error;
      }
    },

    setFilters(filters: Partial<TransactionState['filters']>) {
      this.filters = { ...this.filters, ...filters };
      this.currentPage = 1; // Reset to first page when filters change
      this.fetchTransactions();
    },

    setPage(page: number) {
      this.currentPage = page;
      this.fetchTransactions();
    },

    updateTransaction(status: any) {
      const index = this.transactions.findIndex(t => t.id === status.transactionId);
      if (index !== -1) {
        this.transactions[index] = { ...this.transactions[index], ...status };
      }
      this.fetchStatistics(); // Update statistics when transaction status changes
    }
  }
});