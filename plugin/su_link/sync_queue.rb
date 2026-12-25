module SketchupLink
  # Sync queue: sends changes of the model to the C# server (POST /api/sketchup/changes).
  #
  # The SketchUp API may only be used on the main thread, so the queue has two stages:
  #
  # 1. Main thread. Observers and commands record the IDs of changed and deleted objects
  #    (changed / deleted). During one operation SketchUp may report the same object many
  #    times; the IDs are only collected. When the operation is committed (or after a bridge
  #    command, or by a short fallback timer) flush turns the IDs into plain data records,
  #    skips objects whose data did not change since the last send, and puts the records
  #    into the outbox. An aborted operation discards the collected IDs.
  # 2. Worker thread. Waits for the outbox, takes everything that is there at the moment,
  #    merges records of the same object (the newest wins) and sends them in one request.
  #    If the server is unreachable, the batch is kept and sent again with backoff, merged
  #    with newer changes. The worker never touches the SketchUp API.
  #
  # Records (container_id: the parent PanelContainer, nil at the model root):
  #   { type: 'panel_container', id:, project_id:, container_id:, name:, color:, transformation: }
  #   { type: 'panel', id:, container_id:, project_id:, width_mm:, height_mm:, thickness_mm:,
  #     x_mm:, y_mm:, z_mm:, transformation: }
  #   { type: 'deleted', id: }
  module SyncQueue
    URL = URI('http://127.0.0.1:43126/api/sketchup/changes')
    FALLBACK_FLUSH_SECONDS = 0.5 # changes made outside an operation
    BATCH_WINDOW_SECONDS = 0.2   # the worker waits a bit to collect a burst of changes
    MAX_BATCH = 2_000
    RETRY_DELAYS = [1, 2, 5, 10].freeze

    @pending = {} # id => :changed | :deleted (main thread only, insertion ordered)
    @sent = {}    # id => last record handed to the worker (main thread only)
    @outbox = Queue.new
    @worker = nil
    @timer_id = nil
    @server_unavailable = false

    class << self
      # ---- main thread -----------------------------------------------------------------

      def changed(id)
        @pending[id] = :changed if id
      end

      def deleted(ids)
        Array(ids).each { |id| @pending[id] = :deleted }
      end

      # The operation was aborted: SketchUp restores the model, the collected IDs are void.
      def discard_pending
        @pending.clear
      end

      def start
        @timer_id ||= UI.start_timer(FALLBACK_FLUSH_SECONDS, true) { flush }
        start_worker
      end

      # Turns the collected IDs into records and hands them to the worker.
      def flush(model = Sketchup.active_model)
        return if @pending.empty? || model.nil?

        pending = @pending
        @pending = {}
        registry = SketchupLink.object_registry
        records = []

        pending.each do |id, kind|
          if kind == :deleted
            @sent.delete(id)
            records << [Float::INFINITY, { type: 'deleted', id: id }]
          else
            object = registry.find(id)
            record = record_for(object, model)
            next unless record && @sent[id] != record

            @sent[id] = record
            records << [order_of(object), record]
          end
        end

        # Parents first: outer containers, then nested ones, then panels, then deletions.
        records = records.each_with_index.sort_by { |(order, _record), index| [order, index] }
                         .map { |(_order, record), _index| record }
        @outbox << records unless records.empty?
      rescue StandardError => error
        puts "SketchUp Link: could not prepare changes for the server: #{error.class}: #{error.message}"
      end

      private

      def order_of(object)
        depth = object.ancestors.length
        object.is_a?(PanelContainer) ? depth : 1_000 + depth
      end

      def record_for(object, model)
        return nil unless (object.is_a?(PanelContainer) || object.is_a?(Panel)) && object.entity(model)

        project_id = ProjectSync.project_of(object, model)
        return nil unless project_id # not part of any project: nothing to sync

        data = object.to_h
        common = { id: object.id, project_id: project_id, container_id: object.container_id }
        if object.is_a?(PanelContainer)
          { type: 'panel_container' }.merge(common).merge(
            name: data[:name],
            color: data[:color],
            transformation: data[:transformation]
          )
        else
          { type: 'panel' }.merge(common).merge(
            width_mm: data[:width_mm],
            height_mm: data[:height_mm],
            thickness_mm: data[:thickness_mm],
            edge_front_mm: data[:edge_front_mm],
            edge_back_mm: data[:edge_back_mm],
            edge_left_mm: data[:edge_left_mm],
            edge_right_mm: data[:edge_right_mm],
            x_mm: data[:x_mm],
            y_mm: data[:y_mm],
            z_mm: data[:z_mm],
            transformation: data[:transformation]
          )
        end
      end

      # ---- worker thread -------------------------------------------------------------

      def start_worker
        return if @worker&.alive?

        @worker = Thread.new do
          Thread.current.name = 'SketchupLink sync' if Thread.current.respond_to?(:name=)
          worker_loop
        end
      end

      def worker_loop
        batch = {} # id => record, insertion ordered
        failures = 0

        loop do
          if batch.empty?
            merge(batch, @outbox.pop) # blocks until there is something to send
            sleep BATCH_WINDOW_SECONDS
          end
          merge(batch, @outbox.pop(true)) until @outbox.empty?

          chunk = batch.values.first(MAX_BATCH)
          case post(chunk)
          when :retry
            failures += 1
            sleep RETRY_DELAYS[[failures, RETRY_DELAYS.length].min - 1]
          else # :ok or :rejected (a rejected batch would fail again)
            failures = 0
            chunk.each { |record| batch.delete(record[:id]) }
          end
        end
      rescue StandardError => error
        puts "SketchUp Link: sync worker stopped: #{error.class}: #{error.message}"
      end

      # The newest record of an object replaces the older one.
      def merge(batch, records)
        records.each do |record|
          batch.delete(record[:id])
          batch[record[:id]] = record
        end
      end

      def post(records)
        http = Net::HTTP.new(URL.host, URL.port)
        http.open_timeout = 0.5
        http.read_timeout = 30
        request = Net::HTTP::Post.new(URL.path, 'Content-Type' => 'application/json')
        request.body = JSON.generate(changes: records)
        response = http.request(request)
        @server_unavailable = false
        return :ok if response.is_a?(Net::HTTPSuccess)

        puts "SketchUp Link: server rejected #{records.length} change(s): #{response.code} #{response.body}"
        response.is_a?(Net::HTTPServerError) ? :retry : :rejected
      rescue StandardError => error
        # The server is optional: SketchUp keeps working; report it once, not on every retry.
        unless @server_unavailable
          puts "SketchUp Link: could not reach the server, changes are kept and retried: #{error.message}"
          @server_unavailable = true
        end
        :retry
      end
    end
  end
end
