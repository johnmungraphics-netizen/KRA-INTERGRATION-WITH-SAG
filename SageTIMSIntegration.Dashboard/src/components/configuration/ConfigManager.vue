<template>
    <div class="config-manager">
      <div class="header flex items-center justify-between p-4 bg-white border-b">
        <h2 class="text-xl font-semibold">System Configuration</h2>
        <div class="flex space-x-4">
          <button 
            @click="save"
            class="px-4 py-2 bg-blue-600 text-white rounded hover:bg-blue-700"
            :disabled="!hasChanges">
            Save Changes
          </button>
          <button 
            @click="resetChanges"
            class="px-4 py-2 bg-gray-100 rounded hover:bg-gray-200"
            :disabled="!hasChanges">
            Reset
          </button>
        </div>
      </div>
  
      <div class="grid grid-cols-1 lg:grid-cols-2 gap-6 p-6">
        <!-- System Settings -->
        <div class="bg-white rounded-lg shadow">
          <div class="p-4 border-b">
            <h3 class="text-lg font-medium">System Settings</h3>
          </div>
          <div class="p-4 space-y-4">
            <div class="form-group">
              <label class="block text-sm font-medium mb-1">QR Code Base Path</label>
              <input 
                v-model="settings.qrCodeBasePath"
                type="text"
                class="w-full p-2 border rounded">
            </div>
  
            <div class="form-group">
              <label class="block text-sm font-medium mb-1">Polling Interval (seconds)</label>
              <input 
                v-model.number="settings.pollingIntervalSeconds"
                type="number"
                min="1"
                max="60"
                class="w-full p-2 border rounded">
            </div>
  
            <div class="form-group">
              <label class="block text-sm font-medium mb-1">Batch Size</label>
              <input 
                v-model.number="settings.batchSize"
                type="number"
                min="1"
                max="100"
                class="w-full p-2 border rounded">
            </div>
  
            <div class="form-group">
              <label class="block text-sm font-medium mb-1">Max Retries</label>
              <input 
                v-model.number="settings.maxRetries"
                type="number"
                min="1"
                max="10"
                class="w-full p-2 border rounded">
            </div>
  
            <div class="form-group">
              <label class="block text-sm font-medium mb-1">Transaction Retention Days</label>
              <input 
                v-model.number="settings.transactionRetentionDays"
                type="number"
                min="1"
                class="w-full p-2 border rounded">
            </div>
          </div>
        </div>
  
        <!-- Alert Settings -->
        <div class="bg-white rounded-lg shadow">
          <div class="p-4 border-b">
            <h3 class="text-lg font-medium">Alert Settings</h3>
          </div>
          <div class="p-4 space-y-4">
            <div class="form-group">
              <label class="block text-sm font-medium mb-1">Queue Warning Threshold</label>
              <input 
                v-model.number="settings.queueWarningThreshold"
                type="number"
                min="1"
                class="w-full p-2 border rounded">
            </div>
  
            <div class="form-group">
              <label class="block text-sm font-medium mb-1">Processing Time Threshold (seconds)</label>
              <input 
                v-model.number="settings.processingTimeThreshold"
                type="number"
                min="1"
                class="w-full p-2 border rounded">
            </div>
  
            <div class="form-group">
              <label class="block text-sm font-medium mb-1">Failure Rate Threshold (%




              