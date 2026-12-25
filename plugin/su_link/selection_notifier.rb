module SketchupLink
  # Sends the currently selected Panel or PanelContainer to the C# server
  # (POST /api/sketchup/selection) so the WebUI highlights it in the tree.
  #
  # SelectionObserver fires on the main thread and often emits onSelectionCleared
  # immediately before onSelectionBulkChange on a single click. A short debounce timer
  # collapses those bursts; a worker thread performs the HTTP request off the UI thread.
  module SelectionNotifier
    URL = URI('http://127.0.0.1:43126/api/sketchup/selection')
    DEBOUNCE_SECONDS = 0.05

    @outbox = Queue.new
    @worker = nil
    @timer_id = nil
    @last_payload = nil
    @server_unavailable = false

    class << self
      # ---- main thread ---------------------------------------------------------------

      def schedule
        UI.stop_timer(@timer_id) if @timer_id
        @timer_id = UI.start_timer(DEBOUNCE_SECONDS, false) do
          @timer_id = nil
          notify(Sketchup.active_model)
        end
      end

      def notify(model = Sketchup.active_model)
        return unless model

        payload = payload_for(model)
        return if payload == @last_payload

        @last_payload = payload
        start_worker
        @outbox << payload
      rescue StandardError => error
        puts "SketchUp Link: could not prepare selection update: #{error.class}: #{error.message}"
      end

      private

      def payload_for(model)
        object = selected_object(model)
        if object
          { object_id: object.id, project_id: ProjectSync.project_of(object, model) }
        else
          { object_id: nil, project_id: nil }
        end
      end

      def selected_object(model)
        selection = model.selection
        return nil if selection.nil? || selection.empty?

        registry = SketchupLink.object_registry
        selection.each do |entity|
          next unless entity.is_a?(Sketchup::Group) && entity.valid?

          id = entity.get_attribute(DICT_NAME, 'id')
          object = registry.find(id) if id
          return object if object
        end

        active_path = model.respond_to?(:active_path) ? model.active_path : nil
        if active_path
          active_path.reverse_each do |entity|
            next unless entity.is_a?(Sketchup::Group) && entity.valid?

            id = entity.get_attribute(DICT_NAME, 'id')
            object = registry.find(id) if id
            return object if object
          end
        end

        nil
      end

      # ---- worker thread -------------------------------------------------------------

      def start_worker
        return if @worker&.alive?

        @worker = Thread.new do
          Thread.current.name = 'SketchupLink selection' if Thread.current.respond_to?(:name=)
          worker_loop
        end
      end

      def worker_loop
        loop do
          payload = @outbox.pop
          begin
            loop { payload = @outbox.pop(true) }
          rescue ThreadError
            nil
          end
          post(payload)
        end
      rescue StandardError => error
        puts "SketchUp Link: selection worker stopped: #{error.class}: #{error.message}"
      end

      def post(payload)
        http = Net::HTTP.new(URL.host, URL.port)
        http.open_timeout = 0.5
        http.read_timeout = 2
        request = Net::HTTP::Post.new(URL.path, 'Content-Type' => 'application/json')
        request.body = JSON.generate(payload)
        response = http.request(request)
        @server_unavailable = false
        unless response.is_a?(Net::HTTPSuccess)
          puts "SketchUp Link: selection update rejected: #{response.code} #{response.body}"
        end
      rescue StandardError => error
        @last_payload = nil
        unless @server_unavailable
          puts "SketchUp Link: could not send selection update: #{error.message}"
          @server_unavailable = true
        end
      end
    end
  end
end
